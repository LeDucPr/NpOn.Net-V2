---
name: service-general
description: "Quy chuẩn thẩm quyền Central Query Master của MicroServices/General (NpOn.GeneralService): quản trị tblmaster, fld_query_master, generic_formula, mlg_srv_locale; nguồn sự thật duy nhất cho mọi câu SQL/CQL liên dịch vụ; bộ đệm L1/L2 + Redis Broadcast invalidation và công cụ deploy-queries.ps1."
---

# Kỹ Năng Quản Trị `MicroServices/General` (General Service — Central Query Master Skill)

Tài liệu này quy định kiến trúc, mô hình dữ liệu và quy trình vận hành cho **dịch vụ quản trị truy vấn & siêu dữ liệu trung tâm (`MicroServices/General`)** trong hệ sinh thái **NpOn.Net-V2**.

---

## 1. Thẩm Quyền Central Query Master & Single Source of Truth

- **Vai trò trung tâm (`NpOn.GeneralService`)**:
  - Lắng nghe gRPC HTTP/2 tại cổng `40000`, kế thừa `HttpCommonProgram`, whitelist `AllowedInterServiceIdentities`: `Sso`, `AccountService`, `GeneralService`, `TrackerService`.
  - Là **Single Source of Truth** (*Nguồn sự thật duy nhất*) cho toàn bộ câu lệnh **SQL / CQL / Stored Function** của các microservice (`AccountService`, `TrackerService`, `MigrationService`, v.v.).
- **Quy chuẩn Bắt buộc Liên Dịch Vụ**:
  - Mọi truy vấn đọc, tìm kiếm, phân trang hoặc phân tích dữ liệu ở các service khác **BẮT BUỘC** phải đăng ký mã query (`code`) trong `GeneralService` và giải quyết qua gRPC `FldMasterProtoService.GetExecCommand` (`NpOn.General.Proto`).
  - **TUYỆT ĐỐI CẤM** rải rác raw SQL/CQL phức tạp trực tiếp trong mã nguồn nghiệp vụ của các service tiêu thụ.

---

## 2. Cấu Trúc Siêu Dữ Liệu Lõi (`PgSQLTable/general.sql`)

Hệ CSDL `general` trên PostgreSQL quản lý 4 nhóm bảng trọng yếu:

1. **`tblmaster` (Bảng định nghĩa lệnh thực thi)**:
   - Chứa `id` (UUID), `code` (khóa duy nhất `uq_tblmaster_code`), `description`, `execfunc` (hàm/thủ tục), `query` (mẫu SQL/CQL/ClickHouse SQL), `exectype` (`EExecType.Query` hoặc `EExecType.ExecFunc`), `service_name`, `db_type` (`EDb`: Postgres, YugaBytePg, ClickHouse, MySql, Mssql, Cassandra, ScyllaDb, Redis, ElasticSearch).
2. **`fld_query_master` & View `vw_query_master`**:
   - Định nghĩa danh sách tham số đầu vào gắn theo `tblmaster_id`: `field_name`, `field_type` (mã enum gốc theo từng `EDb`, ví dụ `NpgsqlDbType`), `field_type_string`, `order_sort`.
   - `TblFldMasterQueryBuilder` truy vấn view `vw_query_master` để dựng `CommandRModel` kèm `NpOnDbCommandParamGrpcList` (tuần tự hóa Protobuf qua `ProtoBufMode`).
3. **`generic_formula` & `formula_config` (Động cơ công thức & sinh mã)**:
   - Quản lý quy tắc sinh mã nghiệp vụ tự động (`prefix`, `current_value`, `suffix`, `regex_text`, `block_type`, `data_type`, `logic_type`) thông qua các query chuẩn như `formula_config_search` và `generic_formula_search`.
4. **`mlg_srv_locale` (Kho đa ngôn ngữ phân vùng)**:
   - Bảng phân vùng theo danh sách mã ngôn ngữ (`mlg_srv_country_lang_code`) tự động khởi tạo qua thủ tục `ensure_locale_partitions(lang_codes)`.
   - Toàn bộ truy vấn tra cứu đa ngôn ngữ (`locales_get_by_ids`, `locales_get_by_lang_code`, `locale_get_by_lang_code_and_resource_keys`, `locales_search`) được điều phối tập trung qua `tblmaster`.

---

## 3. Bộ Đệm 2 Tầng L1/L2 & Đồng Bộ Redis Broadcast (Zero-Downtime Cache Invalidation)

- **L2 Cache tại `GeneralService` (`FldMasterService`)**:
  - Sử dụng `IWrapperCacheStore<string, List<TblFldRModel>>` (bật qua `IsUseCachingExecutionGeneralService: true`, TTL mặc định `600` giây) với khóa `code:{code}` và `id:{tblMaterId}`.
  - **Bảo vệ chống ghim cache rỗng (Negative Cache Protection)**: Nếu kết quả truy vấn rỗng (`tblFldObjects.Count == 0`), hệ thống gọi `internalCache.Remove(cacheKey)` ngay lập tức để không khóa chết các query vừa mới deploy.
- **L1 Cache tại các Service tiêu thụ**:
  - `AccountStorageAdapter` (`GeneralProtoCommandClient`) và `TrackerStorageAdapter` giữ bản sao `CommandRModel` trong `ConcurrentDictionary` (L1) để giảm độ trễ gọi gRPC xuống bằng 0 trên hot-path.
- **Quy trình Ghi xuyên & Phát sóng Đồng bộ (`BulkSyncQueries` + Redis Pub/Sub)**:
  1. `FldMasterService.BulkSyncQueries(...)` thực thi `UPSERT` vào `tblmaster` và thay thế `fld_query_master` trong **1 PostgreSQL ACID Transaction duy nhất** (`postgresFactoryWrapper.ExecuteWithTransaction`).
  2. Tải lại từ `vw_query_master` và hoán đổi L2 cache nguyên tử bằng `internalCache.AddOrUpdate(...)` (**TUYỆT ĐỐI KHÔNG gọi `Clear()`** để tránh cache stampede).
  3. Phát đúng **1 sự kiện batch** lên `IRedisBroadcastFactoryWrapper` (`GeneralQuerySyncBroadcastChannel` với `GeneralQuerySyncBroadcastMessage` chứa `Codes`, `DeployVersion`, `IsFullReload`).
  4. Các microservice đang subscribe (`GeneralQuerySyncBroadcastHandler`) tự động gọi `RefreshCodesAsync(...)` cập nhật L1 cache tại chỗ; nếu lỗi mạng tạm thời, vẫn giữ cache hợp lệ cũ để bảo toàn **Zero-Downtime**.

---

## 4. Triển Khai Query 1 Lệnh Zero-Downtime (`deploy-queries.ps1`)

- Công cụ CLI `deploy-queries.ps1` đọc định nghĩa query từ `PgSQLTable/general.sql` (hoặc file SQL/JSON chuyên biệt như `PgSQLTable/general_tracker_queries.sql`) và gọi gRPC `BulkSyncQueries` tới `GeneralService` (`http://localhost:40000`).
- **Các chế độ vận hành chuẩn**:
  - Đồng bộ toàn bộ: `.\deploy-queries.ps1`
  - Đồng bộ chọn lọc theo mã query: `.\deploy-queries.ps1 -Codes account_get_by_id,tracker_system_log_search_by_severity`
  - Đồng bộ lại toàn bộ L1 cache các node: `.\deploy-queries.ps1 -Endpoint http://localhost:40000 -FullReload`
- **Lưu ý thay đổi schema/query**: Mọi bổ sung hoặc sửa đổi query cho bất kỳ service nào đều phải cập nhật vào file SQL nguồn và chạy `BulkSyncQueries` / `deploy-queries.ps1`, không sửa tay trực tiếp trên production DB mà bỏ qua mã nguồn.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **ACID Transaction** | Giao dịch cơ sở dữ liệu toàn vẹn | Bảo đảm cập nhật `tblmaster` và `fld_query_master` thành công trọn vẹn hoặc rollback sạch sẽ. |
| **Atomic Cache Swap** | Hoán đổi bộ nhớ đệm nguyên tử | Cập nhật L2 cache bằng `AddOrUpdate` thay vì `Clear()` để tránh đứt quãng truy vấn đang chạy. |
| **Cache Stampede** | Bão dội ngược bộ nhớ đệm | Hiện tượng hàng loạt request đồng thời đánh thẳng xuống PostgreSQL khi cache bị xóa trắng. |
| **Central Query Master** | Kho quản lý câu truy vấn tập trung | Thẩm quyền của `NpOn.GeneralService` làm đầu mối cung cấp mọi mẫu SQL/CQL cho toàn hệ thống. |
| **CQL (Cassandra Query Language)** | Ngôn ngữ truy vấn Cassandra | Ngôn ngữ truy vấn cho ScyllaDB/Cassandra được khai báo qua `EDb.Cassandra` / `EDb.ScyllaDb` trong `tblmaster`. |
| **Dynamic Master Query** | Truy vấn động cấu hình từ CSDL | Mẫu truy vấn và tham số định kiểu mạnh lưu trong `tblmaster` và `fld_query_master`. |
| **L1 / L2 Caching** | Bộ nhớ đệm 2 tầng RAM & Trung tâm | L1 nằm tại consumer (`ConcurrentDictionary`), L2 nằm tại `GeneralService` (`WrapperCacheStore`). |
| **Negative Cache Protection** | Bảo vệ chống cache kết quả rỗng | Xóa ngay cache key khi không tìm thấy query để tránh ghim lỗi 600s trong lúc đang deploy. |
| **Protobuf Serialization** | Tuần tự hóa nhị phân Protobuf | Đóng gói `NpOnDbCommandParamGrpcList` và `CommandRModel` truyền tốc độ cao qua gRPC. |
| **Redis Broadcast Invalidation** | Phát sóng làm mới bộ nhớ đệm qua Redis | Gửi sự kiện Pub/Sub trên `GeneralQuerySyncBroadcastChannel` để đồng bộ L1 cache giữa các Pod. |
| **Single Source of Truth** | Nguồn sự thật duy nhất | Nguyên tắc chỉ định nghĩa câu SQL/CQL một lần tại `GeneralService` thay vì sao chép nhiều nơi. |
| **Zero-Downtime Deployment** | Triển khai không gián đoạn dịch vụ | Quy trình `deploy-queries.ps1` + `BulkSyncQueries` cập nhật query nóng mà không cần restart service. |
