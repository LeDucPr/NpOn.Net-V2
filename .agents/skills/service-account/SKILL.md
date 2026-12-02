---
name: service-account
description: "Quy chuẩn kiến trúc, bảo mật và truy xuất dữ liệu cho MicroServices/Account (NpOn.AccountService): định danh/phiên/phân quyền, BẮT BUỘC mọi truy vấn CSDL qua GeneralService (GeneralProtoCommandClient/tblmaster), đẩy log bất đồng bộ tới TrackerService, Saga Outbox/Inbox và bảo vệ mật khẩu Argon2id/PBKDF2 + FixedTimeEquals."
---

# Kỹ Năng Thiết Kế & Vận Hành `MicroServices/Account` (Account Service Skill)

Tài liệu này quy định các tiêu chuẩn bắt buộc khi phát triển, bảo trì hoặc rà soát **dịch vụ định danh & phân quyền (`MicroServices/Account`)** trong hệ sinh thái **NpOn.Net-V2**.

---

## 1. Trách Nhiệm Cốt Lõi & Topology Dịch Vụ (`NpOn.AccountService`)

- **Phạm vi nghiệp vụ**: Quản lý tài khoản (`AccountInfoService`), xác thực & phát hành phiên/JWT (`AuthenticationService`), nhóm tài khoản (`AccountGroupService`) và ma trận phân quyền (`AccountPermissionService`).
- **Giao tiếp & Bảo mật liên dịch vụ (`Program.cs`)**:
  - Lắng nghe gRPC HTTP/2 tại cổng `40004`, kế thừa `HttpCommonProgram` và cấu hình **Schema-First gRPC** (`NpOn.Account.Proto`) song song Code-First.
  - Whitelist danh tính liên dịch vụ `AllowedInterServiceIdentities`: `Sso`, `AccountService`, `GeneralService`, `TrackerService` (áp dụng giới hạn `30 MB` / `60s`).
  - Các Domain Entity (`Account`, `AccountInfo`, `AccountGroup`, `AccountLogin`) kế thừa `BaseDomain` và ReadModel kế thừa `BaseAccountRModelFromGrpcTable`.

---

## 2. QUY CHUẨN BẮT BUỘC: Mọi Truy Vấn CSDL Phải Giải Quyết Qua `GeneralService`

- **Cấm tuyệt đối Hardcoded Raw SQL trong tầng nghiệp vụ & StorageAdapter**:
  - Mọi câu lệnh `SELECT` hoặc truy vấn đọc/tìm kiếm phức tạp trong `AccountStorageAdapter` (`AuthenticationStorageAdapter`, `AccountInfoStorageAdapter`, `AccountGroupStorageAdapter`, `AccountPermissionStorageAdapter`) **BẮT BUỘC** tra cứu từ `tblmaster` / `fld_query_master` của **GeneralService** thông qua `IGeneralCommandClient` (`GeneralProtoCommandClient`) dùng gói hợp đồng `NpOn.General.Proto` (`FldMasterProtoService.GetExecCommandAsync`).
  - Không được viết chuỗi SQL thô phân tán trực tiếp trong `Services/` hoặc `StorageAdapter/`.
- **Cơ chế Thực thi & Caching**:
  1. `GeneralProtoCommandClient` kiểm tra **L1 Cache** (`GeneralCommandL1Cache` - `ConcurrentDictionary<string, CommandRModel>`) bằng mã query định kiểu mạnh (`AuthenServiceQueryCode`, `AccountServiceQueryCode`, `AccountPermissionServiceQueryCode`, `AccountGroupServiceCode`).
  2. Nếu cache miss, gọi gRPC sang `GeneralService` (`:40000`) lấy `CommandRModel` (SQL + `NpOnDbCommandParamGrpc` đã khai báo `NpgsqlDbType`).
  3. Truyền tham số qua `.AddParameterValue(name, value)` và thực thi qua **Unified UDAL** (`IPostgresFactoryWrapper.Execute(...)`) với `IObjectPoolStore` (`NpOnWrapperResult`) và **Dynamic IL Emit** (`ToList<T>()`, `ToFirstOrDefault<T>()`).
  4. Khi `GeneralService` triển khai query mới (`deploy-queries.ps1`), `GeneralQuerySyncBroadcastHandler` nhận sự kiện **Redis Broadcast** và gọi `RefreshCodesAsync(...)` để làm mới L1 cache không gián đoạn (zero-downtime).

---

## 3. Quản Lý Phiên, Quyền & Danh Sách Đen Token (Session, RBAC & Redis)

- **Token & Session Lifecycle**:
  - Quản lý thời hạn token (`LoginTokenExpiresTime`, `RefreshTokenExpiredTime`), đồng bộ lịch sử đăng nhập/đăng xuất bất đồng bộ qua RabbitMQ (`AccountSaveLoginRabbitMqConsumer`, `AccountSaveLogoutRabbitMqConsumer`) hoặc Kafka (`AccountSaveLoginKafkaConsumer`).
- **Token Revocation & Permission Cache (`AccountTokenAndPermissionRedisRepository`)**:
  - Lưu trữ và vô hiệu hóa cache phân quyền ngoại lệ theo `accountId` (`DeleteCachingPermissionExceptionsByAccountId`), hỗ trợ thu hồi token (Blacklist / Token Revocation) trên Dragonfly/Redis khi đổi trạng thái tài khoản (`ChangeAccountStatus`) hoặc đăng xuất.

---

## 4. Đẩy Log Bất Đồng Bộ Fire-and-Forget Tới `TrackerService`

- **Không chặn luồng xác thực (Zero Hot-Path Blocking)**:
  - `NpOn.AccountService` tích hợp `TrackerLogProtoService.TrackerLogProtoServiceClient` (`NpOn.Tracker.Proto` trỏ tới `TrackerServiceUrl`, cổng `40003`) và/hoặc `IZeroMqTwoWayFactory.TrySendTo(...).FireAndForget()`.
  - Mọi sự kiện đăng nhập, đổi mật khẩu, khóa tài khoản (`SecurityAudit`) hoặc lỗi ngoại lệ phải đẩy theo cơ chế **Fire-and-Forget**, tuyệt đối không `await` ghi ClickHouse đồng bộ trong API đăng nhập.
  - Không bao giờ ghi mật khẩu thô, JWT hoặc refresh token vào log.

---

## 5. Giao Dịch Phân Tán Saga Outbox/Inbox & Khóa Xung Đột

- **Non-blocking Local Transactions & Pipeline**:
  - Sử dụng `NpOnDbTransactionPipeline` và `NpOnServiceTransactionPipeline` (`CommonProcess` + `pipelineScope.Next(...)`) để thực thi cập nhật CSDL cục bộ và kích hoạt chuỗi bước kế tiếp an toàn.
- **Transactional Outbox / Inbox & Optimistic Concurrency Control (OCC)**:
  - Mọi thực thể tham gia Saga phải kiểm tra `version` (`WHERE version = @expected_version`) để chống **Lost Update** (*Mất cập nhật do ghi đè*).
  - Ghi sự kiện vào bảng Outbox trong cùng giao dịch PostgreSQL với nghiệp vụ (chống **Dual-Write**), dùng `Partition Key = entity_key` khi phát lên RabbitMQ/Kafka và kiểm tra Inbox trước khi áp dụng sự kiện để bảo đảm **Idempotency** (*Tính bất biến khi lặp lại*).

---

## 6. Tăng Cường Bảo Mật Mật Khẩu & Chống Timing Attack (`Argon2id` / `PBKDF2` + `FixedTimeEquals`)

- **Chuẩn băm mật khẩu hiện đại**:
  - Mọi chức năng tạo/đổi mật khẩu mới bắt buộc dùng **Argon2id** (hoặc **PBKDF2** chuẩn công nghiệp với `HashAlgorithmName.SHA256`/`SHA512`, số vòng lặp cao và **salt ngẫu nhiên riêng cho từng tài khoản**); có lộ trình di trú dần các hash legacy (`Rfc2898DeriveBytes.Pbkdf2` kế thừa) khi người dùng đăng nhập thành công.
  - Tuyệt đối không dùng thuật toán băm nhanh không salt như MD5/SHA1 trần để lưu mật khẩu.
- **Phòng thủ Timing Attack (CWE-208)**:
  - Khi so sánh password hash, API secret, HMAC hoặc reset token, **BẮT BUỘC** sử dụng `CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes)` thay vì toán tử `==` hoặc `SequenceEqual`, loại bỏ hoàn toàn nguy cơ rò rỉ thông tin qua chênh lệch thời gian phản hồi.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Argon2id** | Thuật toán băm mật khẩu Argon2id | Thuật toán băm mật khẩu chuẩn hiện đại kháng GPU/ASIC với bộ nhớ và vòng lặp cấu hình được. |
| **Central Query Master** | Kho quản lý câu truy vấn tập trung | Kiến trúc tra cứu mọi câu SQL/CQL từ `GeneralService` (`tblmaster`) thay vì hardcode rải rác. |
| **Dual-Write** | Ghi kép không nguyên tử | Lỗi ghi DB thành công nhưng ghi Message Broker thất bại; khắc phục bằng Transactional Outbox. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Cơ chế ánh xạ kết quả CSDL sang `AccountRModel` với tốc độ native và Zero-Allocation. |
| **Fire-and-Forget** | Gửi bất đồng bộ không chờ phản hồi | Đẩy audit/log sang `TrackerService` mà không chặn luồng xử lý đăng nhập/xác thực. |
| **FixedTimeEquals** | So sánh hằng số thời gian | Hàm `CryptographicOperations.FixedTimeEquals` ngăn chặn tấn công dò bí mật qua độ trễ. |
| **Idempotency** | Tính bất biến khi lặp lại | Đảm bảo consumer xử lý trùng event RabbitMQ/Kafka chỉ tạo ra đúng một kết quả duy nhất. |
| **L1 Cache** | Bộ nhớ đệm tầng 1 trong RAM | `GeneralCommandL1Cache` lưu `CommandRModel` ngay tại `AccountStorageAdapter` và đồng bộ qua Redis. |
| **Optimistic Concurrency Control (OCC)** | Kiểm soát xung đột lạc quan | Kiểm tra cột `version` khi cập nhật tài khoản nhằm ngăn ghi đè dữ liệu cũ (Lost Update). |
| **PBKDF2** | Thuật toán dẫn xuất khóa băm mật khẩu | Thuật toán băm lặp nhiều vòng kèm salt làm chậm tấn công dò mật khẩu brute-force. |
| **Redis Broadcast** | Phát sóng đồng bộ qua Redis Pub/Sub | Kênh nhận sự kiện cập nhật query từ `GeneralService` để làm mới L1 cache tức thời. |
| **StorageAdapter** | Bộ chuyển đổi tầng lưu trữ | Lớp cô lập gọi `GeneralProtoCommandClient` và `IPostgresFactoryWrapper` khỏi tầng Service. |
| **Timing Attack** | Tấn công đo thời gian | Lỗ hổng suy đoán chuỗi bí mật dựa trên thời gian so sánh từng byte (CWE-208). |
| **Transactional Outbox / Inbox** | Hộp thư đi / đến gắn giao dịch CSDL | Cơ chế lưu vết sự kiện và chống trùng lặp cho giao dịch phân tán Saga không khóa. |
| **Unified UDAL** | Tầng truy cập dữ liệu hợp nhất | Hạ tầng thực thi truy vấn của `NpOn.Net-V2` kết hợp `SemaphoreSlim` và `ObjectPoolStore`. |
