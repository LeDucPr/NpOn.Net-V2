---
name: service-sso-gateway
description: "Quy chuẩn kiến trúc và bảo mật cho Cổng vào SSO/API Gateway (Controllers/NpOn.SSO): ranh giới Gateway/BFF, lộ trình Thin Edge Gateway, xác thực JWT/RBAC, giới hạn 30 MB / 60s, cấm Driver DB, whitelist EInterServiceIdentity và đẩy log bất đồng bộ qua TrackerGatewayLoggingMiddleware kèm che giấu bí mật."
---

# Kỹ Năng Thiết Kế & Kiểm Định `Controllers/NpOn.SSO` (SSO Gateway / BFF Skill)

Tài liệu này quy định các nguyên tắc kiến trúc, ranh giới bảo mật và quan sát hệ thống bắt buộc đối với **API Gateway (`Controllers/NpOn.SSO`)** và các **BFF (Backend for Frontend)** (*Lớp backend trung gian theo miền/giao diện*) trong hệ sinh thái **NpOn.Net-V2**.

---

## 1. Ranh Giới Lớp & Cấm Tuyệt Đối DB Driver (Zero DB Drivers in Gateway)

- **Chức năng được phép tại `Controllers/NpOn.SSO`**:
  - Đóng vai trò **Dual-Pipeline gRPC** (*Đường ống kép HTTP/1.1 + HTTP/2*): tiếp nhận RESTful JSON tại cổng `14023` và Public gRPC (`SsoAccountProtoGrpcService`) tại cổng `15023`.
  - Xác thực **JWT (JSON Web Token)** (*Thẻ thông hành JSON có chữ ký số*), kiểm tra quyền **RBAC (Role-Based Access Control)** (*Kiểm soát truy cập theo vai trò*), cấu hình CORS, Rate Limiting và ánh xạ DTO đầu vào/đầu ra (`FluentValidation`, `OutputModels`).
  - Chỉ giao tiếp xuống backend qua **Schema-First gRPC** (*gRPC ưu tiên hợp đồng `.proto`*) bằng các gói NuGet hợp đồng (`NpOn.Account.Proto`, `NpOn.Sso.Proto`, `NpOn.Tracker.Proto`) đăng ký qua `AddProtoConnectService(...)` + `RegisterSchemaFirstGrpcClientLoadBalancing<TClient>()`.
- **TUYỆT ĐỐI CẤM**:
  - Không được tham chiếu trực tiếp bất kỳ driver CSDL hoặc gói lưu trữ nào (`Npgsql`, `SqlConnection`, `MySqlConnector`, `StackExchange.Redis`, `NpOn.CommonDb`, `NpOn.*Factory`).
  - Không được tham chiếu chéo DLL nghiệp vụ nội bộ (`NpOn.IAccountService`, `NpOn.IGeneralService`, `*StorageAdapter`, `*ServiceDomain`).
  - Mọi vi phạm ranh giới sẽ bị chặn ở Giai đoạn 1 của `run-harness.ps1`.

---

## 2. Lộ Trình Tiến Hóa Thin Edge Gateway & Tách BFF (Gateway / BFF Boundaries)

- **Chống mẫu Monolithic Gateway** (*Cổng vào nguyên khối bị phình to*): Tuyệt đối không dồn Controller của mọi miền nghiệp vụ (Y tế, IoT, Thanh toán, CRM) vào chung `Controllers/NpOn.SSO`.
- **Kiến trúc mục tiêu Thin Edge Gateway** (*Cổng biên mỏng*):
  - Lớp ngoài cùng (`YARP` / `Envoy Ingress` / `APISIX`) chỉ xử lý TLS Termination, WAF, Rate Limiting và định tuyến đường dẫn (`/api/auth/*`, `/api/medical/*`, `/api/iot/*`).
  - Tách các **BFF** độc lập theo miền (`NpOn.SSO` chỉ giữ Auth/Identity/Account/Permission; các miền khác kế thừa `HttpCommonProgram` và dùng chung `NpOn.TokenValidatorExtUse`).

---

## 3. Xác Thực JWT, RBAC & Chế Độ Hỗn Hợp (JWT / RBAC & Mixed Gateway Mode)

- **Stateless JWT & RBAC (`NpOn.TokenValidatorExtUse`)**:
  - `TokenValidationMiddleware` xác thực chữ ký JWT cục bộ qua `ContextService.ValidateToken(...)`, kiểm tra claim `TokenCreatedUtc`, `MinuteExpirePrefix`, `SessionCode`, `Sid` với độ trễ bằng 0 (không gọi gRPC kiểm tra từng request).
  - `PermissionValidationMiddleware` đánh giá cặp thuộc tính `[PermissionController]` và `[PermissionRequired]` theo `EPermission` bitmask kết hợp `AuthenService.CheckLogonPermissionExceptionControllers(...)` (loại trừ ngoại lệ theo từng `accountId` và `accessControllerCode`).
- **Mixed Gateway Mode** (*Chế độ xác thực hỗn hợp tại Gateway*):
  - Route REST `/api/*` dùng JWT/Cookie người dùng (trừ các action gắn `[AllowAnonymous]` như Login/Signup).
  - Mọi endpoint gRPC nội bộ/S2S (`SsoAccountProtoGrpcService`) bắt buộc đi qua cơ chế xác thực liên dịch vụ (`GrpcServerAuthInterceptor`), không được mở nặc danh.

---

## 4. Giới Hạn Tải 30 MB / 60s & Whitelist `EInterServiceIdentity`

- **Giới hạn tài nguyên chống DoS/OOM (`InterServiceAuthConfigHelper`)**:
  - `GrpcMaxMessageSizeBytes: 31457280` (**30 MB**).
  - `GrpcTimeoutSeconds: 60` (**60 giây**).
  - Bắt buộc cấu hình nhất quán cả trong `Controllers/NpOn.SSO/appsettings.yaml` và manifest `Kubernetes/05-microservices/sso-controller.yaml`.
- **Strict `EInterServiceIdentity` Whitelist**:
  - Trong `Controllers/NpOn.SSO/Program.cs`, khai báo tường minh `AllowedInterServiceIdentities`:
    - `EInterServiceIdentity.AccountService`
    - `EInterServiceIdentity.GeneralService`
  - Cấu hình tương ứng `InterServiceAllowedIdentities: "AccountService,GeneralService"`, hỗ trợ 3 chế độ `InterServiceAuthMode`: `"Jwt"` | `"Mtls"` | `"ServiceMesh"`.
  - Trong chế độ `ServiceMesh`, chỉ tin cậy `InterServiceTrustedProxyIps` (`127.0.0.1,::1`) để chống **XFF Spoofing** (*Giả mạo header IP nguồn*) và áp dụng **SANITIZE_SET** cho header **XFCC (`x-forwarded-client-cert`)**.

---

## 5. Đẩy Log Bất Đồng Bộ Fire-and-Forget & Che Giấu Bí Mật (`NpOn.TrackerLogAppExtUse`)

- **Đăng ký & Middleware Pipeline**:
  - `Controllers/NpOn.SSO/Program.cs` đăng ký `AddTrackerLogPipeline()` và kích hoạt `UseTrackerGatewayLogging()` (bật qua cấu hình `IsUseTrackerLogPipeline: true`, `TrackerLogCapturePayload: true`, `TrackerServiceUrl`).
  - `TrackerGatewayLoggingMiddleware` (HTTP/1.1 REST) và `TrackerGrpcLoggingInterceptor` (gRPC) tự động thu thập `TraceId`, `CorrelationId`, `Method`, `Path`, `StatusCode`, `DurationMs`, `ClientIp`, `AccountId`, phân loại 3 mức `Normal` / `Warning` / `Error` và chi tiết ngoại lệ.
- **Bắt buộc Non-Blocking Fire-and-Forget**:
  - `TrackerLogChannelPublisher.TryPublish(...)` đẩy bản ghi vào 3 bounded channel tách biệt (`Error`, `Warning`, `Normal`), **tuyệt đối không block hoặc ném exception ra luồng xử lý request của người dùng**.
  - `TrackerLogBackgroundFlusher` (`BackgroundService`) gom lô và gửi bất đồng bộ qua `TrackerLogProtoService.TrackerLogProtoServiceClient.PushLogsAsync`.
- **Secret & Credential Masking** (*Che giấu bí mật*):
  - Mọi payload hoặc query/header trước khi gửi log phải đi qua `SensitiveDataMasker`, tự động thay thế các khóa nhạy cảm (`password`, `pwd`, `token`, `secret`, `authorization`, `cookie`, `apikey`, `jwt`, `connectionstring`) bằng `"***"` và cắt ngắn payload vượt ngưỡng an toàn.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **BFF (Backend for Frontend)** | Lớp backend theo miền/giao diện | Dịch vụ API tách riêng theo từng miền nghiệp vụ gọi xuống microservices qua gRPC. |
| **Dual-Pipeline gRPC** | Đường ống gRPC kép | Phục vụ đồng thời REST JSON (`:14023`) và Public gRPC (`:15023`) trên `NpOn.SSO`. |
| **Fire-and-Forget** | Gửi bất đồng bộ không chờ phản hồi | Đẩy log telemetry vào bounded channel trong RAM để trả response cho client ngay lập tức. |
| **JWT (JSON Web Token)** | Thẻ thông hành JSON có chữ ký số | Token chứa thông tin phiên và quyền hạn dùng xác thực stateless tại Gateway. |
| **Mixed Gateway Mode** | Chế độ xác thực hỗn hợp tại Gateway | Cho phép REST `/api` xác thực JWT người dùng nhưng luôn kiểm tra nghiêm ngặt mọi lời gọi gRPC. |
| **Monolithic Gateway** | Cổng vào nguyên khối bị phình to | Anti-pattern dồn toàn bộ nghiệp vụ vào một project Gateway duy nhất gây nghẽn deploy. |
| **Payload Limit** | Giới hạn kích thước dữ liệu truyền | Mức trần `30 MB` (`31457280` bytes) và timeout `60s` chống cạn kiệt RAM và treo kết nối. |
| **RBAC (Role-Based Access Control)** | Kiểm soát truy cập theo vai trò | Cơ chế kiểm tra quyền theo `[PermissionController]` và `[PermissionRequired]` tại Gateway. |
| **SANITIZE_SET** | Làm sạch và ghi đè header XFCC | Quy tắc Envoy xóa XFCC giả mạo từ ngoài và chỉ gán danh tính từ chứng chỉ mTLS hợp lệ. |
| **Schema-First gRPC** | gRPC ưu tiên hợp đồng `.proto` | Giao tiếp liên dịch vụ qua gói NuGet `NpOn.*.Proto`, loại bỏ phụ thuộc DB driver ở Gateway. |
| **Secret Masking** | Che giấu thông tin bí mật | Thay thế mật khẩu, token, JWT, chuỗi kết nối bằng `"***"` trước khi đẩy log sang `TrackerService`. |
| **Thin Edge Gateway** | Cổng biên mỏng ở rìa hệ thống | Gateway chỉ đảm nhiệm TLS, WAF, Rate Limit và định tuyến xuống các BFF độc lập. |
| **XFF Spoofing** | Giả mạo IP qua header `X-Forwarded-For` | Kỹ thuật chèn IP giả để vượt mặt kiểm tra proxy nội bộ, bị chặn bằng `InterServiceTrustedProxyIps`. |
| **Zero DB Drivers** | Không chứa driver cơ sở dữ liệu | Quy chuẩn tuyệt đối cấm Gateway tham chiếu `Npgsql`, `SqlConnection`, hay Redis/DB factory. |
