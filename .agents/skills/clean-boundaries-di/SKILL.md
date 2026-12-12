---
name: clean-boundaries-di
description: "Quy chuẩn ranh giới hệ thống và Dependency Injection (DI) sạch cho Microservices .NET trong NpOn.Net-V2: quy tắc phụ thuộc hướng tâm, tách HttpEdgeProgram (trước đây là HttpCommonProgram) vs GrpcWorkerProgram, Composition Root và nhóm Platform (NpOn.Hosting.AspNetCore, NpOn.Security.Jwt, NpOn.Observability.Tracker), Ports & Adapters tách bạch Broker/DB, chống Service Locator, Captive Dependency, Static Side-Effects và kiểm định ranh giới tự động."
---

# Kỹ Năng Ranh Giới Hệ Thống & Dependency Injection Sạch (`Clean Boundaries & DI Skill`)

Kỹ năng này chuẩn hóa ranh giới kiến trúc phân tầng và cách tổ chức **Dependency Injection (DI)** (*Tiêm phụ thuộc*) an toàn, cô lập và dễ kiểm thử cho toàn bộ hệ sinh thái **NpOn.Net-V2**.

> **Nguồn tham chiếu chuẩn thực hành từ GitHub:**
> - `https://github.com/dotnet/docs/blob/main/docs/core/extensions/dependency-injection/guidelines.md` (Microsoft DI Guidelines: chống Captive Dependency, chống Service Locator, cấm `BuildServiceProvider()`)
> - `https://github.com/jasontaylordev/CleanArchitecture` & `https://github.com/ardalis/CleanArchitecture` (Inward Dependency Rule, Composition Root, Ports & Adapters)
> - `https://github.com/benmorris/netarchtest` (`NetArchTest` Architecture Fitness Functions tự động phát hiện rò rỉ ranh giới)

---

## 1. Quy Tắc Phụ Thuộc Hướng Tâm & Ranh Giới Tầng `NpOn.Net-V2`

- **Chiều phụ thuộc bắt buộc (Inward Dependency Rule):**
  - `Protos/NpOn.*.Proto` & `Domain` / `Definitions` (`record`, Strongly-Typed Enums) → tầng lõi không phụ thuộc hạ tầng hay Web Host.
  - `Application / Service` (`MicroServices/*/Service`) → chỉ phụ thuộc vào **Ports** (*Cổng giao tiếp trừu tượng* như `ISystemLogStorageAdapter`, `ITelemetryLogPublisher`, `IObjectPoolStore`) và `Protos/`.
  - `Adapters / Infrastructure` (`Common/DataProviders/NpOn.Data.*`, `Common/Messaging/NpOn.Messaging.*`, `Common/Platform/*`, `Common/Saga/NpOn.Saga.*` và các adapter lưu trữ tầng microservice; tên cũ trước hợp nhất: `*ExtCm`, `*Factory`, `*AppExtUse`, `*StorageAdapter`) → cài đặt Port, gói gọn driver (`Npgsql`, `ClickHouse.Client`, `Cassandra`, `RabbitMQ.Client`, `Confluent.Kafka`).
  - `Program.cs` (**Composition Root** — *Gốc lắp ghép*) → tầng ngoài cùng duy nhất được phép nối Adapters vào Ports.
- **Các đường ranh giới TUYỆT ĐỐI CẤM vi phạm:**
  1. **Cấm `Common/` → `MicroServices/*`:** Thư viện dùng chung (`NpOn.Observability.Tracker`, `NpOn.Grpc`, `NpOn.Hosting.AspNetCore`, `NpOn.Security.Jwt` — trước hợp nhất là `NpOn.TrackerLogAppExtUse`, `NpOn.CommonGrpcCall`, `NpOn.CommonApplication`) chỉ được tham chiếu **Schema-First Contract** (`Protos/NpOn.Tracker.Proto`) hoặc interface đặt trong `Common/`. Tuyệt đối không tham chiếu `MicroServices/Tracker/*` gây đảo ngược DAG build như bài học của `facare-aiot-backend`.
  2. **Cấm `MicroServices/*` → `Controllers/*`:** Microservices không bao giờ tham chiếu `Controllers/NpOn.SSO` hay bất kỳ Web Gateway host nào.
  3. **Tách biệt Web Host vs gRPC Worker Host:** `HttpEdgeProgram` (tiền thân `HttpCommonProgram`: `AddControllers()`, CORS, Rate Limiter, ForwardedHeaders, `tusdotnet`) chỉ dùng cho Gateway/BFF (`Controllers/NpOn.SSO`); các Microservice gRPC thuần (`AccountService`, `NpOn.QueryService` — trước đây là `GeneralService`, `TrackerService`; trước đây còn có `MigrationService`) dùng lớp nền `GrpcWorkerProgram` / `CommonProgram` trong `NpOn.Hosting.AspNetCore` gọn nhẹ, không kéo thừa MVC hay `tusdotnet`.
  4. **Cấm DB Driver trong Gateway (`Controllers/`) & Service không sử dụng:** `Controllers/NpOn.SSO` tuyệt đối không chứa `Npgsql`, `ClickHouse`, `Cassandra`, `StackExchange.Redis`, `NpOn.Data` / `Common/DataProviders/NpOn.Data.*` hay adapter lưu trữ (`*StorageAdapter`). Các Microservice (như `NpOn.QueryService`) cũng không được kéo gói driver DB không kết nối trực tiếp (ví dụ `MySqlConnector`) chỉ để đọc tên enum — phải tách qua bộ phân giải trừu tượng trong `Common/`.
  5. **Ports & Adapters cho Message Broker & Telemetry:** Logic nghiệp vụ (`AuthenticationService`, `NpOn.QueryService`, ...) tuyệt đối không gọi trực tiếp `RabbitMQ.Client` hay tự cấu hình Exchange/Channel; phải đi qua Port (`ITelemetryLogPublisher`, `ISagaEventBus`) gắn tại Composition Root.
  6. **Quy tắc hướng tâm cho `NpOn.Security.Jwt` (trước đây là `NpOn.TokenValidatorExtUse`):** Tuyệt đối **0** tham chiếu tới `NpOn.Account.*` (`NpOn.Account.Proto`, `NpOn.AccountEnum`, `NpOn.ShareAccountConstant`) hay `MicroServices.*` bên trong `Common/`. Đặt các **Ports** trung lập (`IAuthenticationSessionClient`, `IPermissionControllerSyncClient`, `SecurityClaimConstants`) trong `Common/Platform/NpOn.Security.Jwt`, còn các gRPC adapter cụ thể (`AccountGrpcSessionClient`, `AccountGrpcPermissionSyncClient`) đặt tại `Controllers/NpOn.SSO`.
  7. **Cấm `Microsoft.NET.Sdk.Web` trên thư viện lớp trong `Common/` (**SDK Bloat** — *Phình to SDK Web*):** Toàn bộ class library dưới `Common/` (`<OutputType>Library</OutputType>`) **BẮT BUỘC** dùng `<Project Sdk="Microsoft.NET.Sdk">` (chỉ khai báo `<FrameworkReference Include="Microsoft.AspNetCore.App" />` khi thực sự cần kiểu ASP.NET Core/Kestrel/HTTP, và kiểm chứng tương thích `Directory.Build.targets` + `build-common.ps1`).

---

## 2. Quy Chuẩn Tổ Chức **Composition Root** & Nhóm Platform Extensions (`*AppExtUse` cũ)

- **Một quy ước mở rộng `IServiceCollection` thống nhất:**
  - Mọi gói mở rộng nền tảng dưới `Common/Platform/*` (`NpOn.Hosting.AspNetCore`, `NpOn.Security.Jwt`, `NpOn.Observability.Tracker`, `NpOn.Grpc` — trước hợp nhất nằm tại `Common/Applications/ApplicationExtensions/*AppExtUse/`) phải cung cấp cặp phương thức rõ nghĩa:
    - `Add{Feature}(this IServiceCollection services, IConfiguration config, Action<TOptions>? configure = null)`: **Chỉ** đăng ký dịch vụ vào container, chạy đồng bộ, nhanh, **không** thực hiện I/O blocking (`GetAwaiter().GetResult()`) hay gọi `BuildServiceProvider()`.
    - `Use{Feature}(this IApplicationBuilder app)`: **Chỉ** gắn middleware/endpoint vào pipeline khi cấu hình bật.
- **Options Pattern có kiểm định lúc khởi động:**
  - Dùng `IOptions<TOptions>` / `IOptionsMonitor<TOptions>` kết hợp `ValidateDataAnnotations()` + `ValidateOnStart()` thay cho việc gọi rải rác `EApplicationConfiguration.*.GetAppSettingConfig()` bên trong constructor của từng service.
- **Kiểm soát đăng ký trùng lặp & sai kiểu (**Single-Registration Rule** — *Quy tắc đăng ký duy nhất*):**
  - Không đăng ký cùng một service hai lần ở cả `CommonProgram` lẫn `Program.cs` con (ưu tiên `TryAddSingleton` / `TryAddScoped` trong extension dùng chung).
  - **Đăng ký duy nhất `IObjectPoolStore`:** Chỉ dùng 1 điểm đăng ký (`TryAddSingleton` hoặc `AddNpOnObjectPool<T>(poolSize)` với giá trị mặc định an toàn `>= 1`, tuyệt đối không để `AsDefaultInt()` trả `0` vào `PreAllocate(...)`, không vừa `AddSingleton<IObjectPoolStore>` vừa `AddSingleton(store)`).
  - **Cấm trùng lặp MVC & `ILogAction`:** Không gọi `services.AddControllers()` hai lần trong cùng `Program.cs`; không duy trì 2 cặp `ILogAction`/`LogAction` trùng lặp ở hai namespace với lifetime xung đột.
  - Tiêm đúng generic logger `ILogger<ConcreteService>` tại lớp triển khai cuối cùng (tránh tiêm nhầm `ILogger<CommonService>` như trong `TrackerLogService` làm mất tên `SourceContext` trên Grafana/Loki).

---

## 3. Các Phản Mẫu DI Bắt Buộc Cấm (`DI Anti-Patterns`)

| Phản mẫu bị cấm | Biểu hiện nguy hiểm | Giải pháp đúng chuẩn trong `NpOn.Net-V2` |
| :--- | :--- | :--- |
| **Global Static Side-Effect** (*Hiệu ứng phụ tĩnh toàn cục*) | Constructor của dịch vụ DI ghi đè delegate static (như `TraceContext.RegisterChannelLogSink(...)` ở `facare`), gây xung đột khi chạy nhiều `WebApplicationFactory` test song song. | Tiêm `ITelemetryLogPublisher` qua constructor hoặc dùng `ActivityListener` / `AsyncLocal` gắn theo từng scope/host. |
| **Captive Dependency** (*Phụ thuộc bị giam cầm*) | `Singleton` (hoặc `IHostedService`) nhận trực tiếp dịch vụ `Scoped` hoặc `IDisposable` `Transient` trong constructor. | Tạo `IServiceScopeFactory.CreateScope()` (kèm `using`) bên trong vòng lặp xử lý của `BackgroundService`, hoặc giữ trạng thái qua `IOptionsMonitor<T>`. |
| **Service Locator** (*Bộ định vị dịch vụ*) | Tiêm `IServiceProvider` vào service nghiệp vụ để gọi `.GetRequiredService<T>()`, che giấu các phụ thuộc thực sự. | Dùng **Constructor Injection** tường minh; chỉ cho phép `IServiceScopeFactory` tại Background Worker / Middleware / Composition Root. |
| **Post-Resolution Mutable State** (*Đột biến sau resolve*) | Resolve `Transient` interceptor rồi gán tay thuộc tính (`interceptor.Host = url`) hoặc gọi `Func<IServiceCollection, string, Task>` không `await`. | Truyền cấu hình bất biến (immutable options / named client factory) ngay lúc đăng ký DI đồng bộ. |
| **Manual `BuildServiceProvider()`** | Gọi `services.BuildServiceProvider()` bên trong hàm `Add*()` tạo ra 2 bản sao `Singleton` độc lập và rò rỉ `IDisposable`. | Dùng overload đăng ký factory `(sp => ...)` do DI container quản lý. |

---

## 4. Kiểm Định Ranh Giới Tự Động (`Architecture Fitness Functions`)

- **Bật kiểm định DI mặc định:** Cấu hình `ValidateScopes = true` và `ValidateOnBuild = true` (ít nhất trong môi trường `Development` và bộ test CI) để bắt lỗi thiếu đăng ký hoặc **Captive Dependency** ngay lúc khởi động.
- **Kiểm tra ranh giới tự động trong `Test/NpOn.Core.Tests` & `run-harness.ps1`:**
  - Giữ vững Giai đoạn 1 của `run-harness.ps1` quét DB driver trong `Controllers/`.
  - Khuyến nghị bổ sung test dựa trên `NetArchTest.Rules` trong `ArchitectureComplianceTests` để khẳng định:
    1. `Common.*` không tham chiếu bất kỳ namespace `MicroServices.*` hay `Controllers.*` nào.
    2. `Controllers.*` không tham chiếu `Common/DataProviders/NpOn.Data.*` (trước đây là `*.ExtCm`, `*.Factory`), adapter lưu trữ (`*StorageAdapter`) hay DB driver.
    3. `MicroServices.*.Service` không tham chiếu chéo sang project `Controllers.*`.

---

## 5. Liên Kết Quy Chuẩn Liên Quan (Cross-References)

- **Kiến trúc Fluent Extension `.Method()` chuẩn `.NET 10`** (`AddNpOn*` / `With*` / `UseNpOn*` / `MapNpOn*`, `IOptions<T>` + `ValidateOnStart`, tách Host/SDK): xem [dotnet-fluent-extension-architecture](../dotnet-fluent-extension-architecture/SKILL.md).
- **Quy trình Kiểm soát chéo & Bộ tiêu chí Phê duyệt 10 điểm (`CR-01`–`CR-10`)**: xem [cross-review-governance](../cross-review-governance/SKILL.md).

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Architecture Fitness Function** | Hàm kiểm định thể lực kiến trúc | Bộ unit test tự động (`NetArchTest` / `ArchitectureComplianceTests`) đánh rớt CI khi phát hiện phụ thuộc sai tầng. |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI khi một `Singleton` giữ `Scoped` hoặc `IDisposable` `Transient`, gây lỗi đa luồng hoặc rò rỉ tài nguyên. |
| **Composition Root** | Gốc lắp ghép phụ thuộc | Điểm duy nhất tại tầng khởi chạy (`Program.cs`) kết nối mọi interface Port với Implementation Adapter. |
| **Constructor Injection** | Tiêm phụ thuộc qua hàm khởi tạo | Hình thức DI chuẩn giúp khai báo tường minh mọi phụ thuộc của lớp ngay tại chữ ký constructor. |
| **Dependency Injection (DI)** | Tiêm phụ thuộc | Kỹ thuật đảo ngược điều khiển giúp module nghiệp vụ nhận abstraction thay vì tự khởi tạo concrete dependency. |
| **Dual Container Bug** | Lỗi hai container DI song song | Lỗi phát sinh khi gọi `services.BuildServiceProvider()` trong bước đăng ký, tạo nhiều thực thể `Singleton` trùng lặp. |
| **Global Mutable State** | Trạng thái tĩnh thay đổi toàn cục | Biến `static` bị ghi đè khi chạy (như `_channelLogSink`), phá hủy tính cô lập giữa các host và bài test song song. |
| **Inward Dependency Rule** | Quy tắc phụ thuộc hướng tâm | Nguyên tắc các tầng hạ tầng và ứng dụng hướng phụ thuộc vào hợp đồng cốt lõi, không bao giờ đảo chiều ra ngoài. |
| **Options Pattern** | Mẫu cấu hình định kiểu mạnh | Đóng gói cấu hình vào class POCO qua `IOptions<T>` / `ValidateOnStart()` thay vì đọc chuỗi cấu hình thô rải rác. |
| **Ports and Adapters** | Kiến trúc Cổng và Bộ chuyển đổi | Tách biệt giao diện trừu tượng (Port) khỏi triển khai kỹ thuật (gRPC, ClickHouse, RabbitMQ, File WAL). |
| **Post-Resolution Mutation** | Đột biến đối tượng sau khi resolve | Thói quen resolve service từ DI rồi gán lại thuộc tính trạng thái (`i.Host = url`), dễ gây race condition. |
| **SDK Bloat** | Phình to SDK Web trong thư viện | Tình trạng class library trong `Common/` khai báo `Microsoft.NET.Sdk.Web` kéo theo MVC/Kestrel/Razor không cần thiết. |
| **Service Locator Anti-Pattern** | Phản mẫu Bộ định vị dịch vụ | Truyền `IServiceProvider` vào logic nghiệp vụ để tự lấy service, làm mờ ranh giới phụ thuộc và khó viết unit test. |
| **Single-Registration Rule** | Quy tắc đăng ký duy nhất | Chỉ đăng ký mỗi thành phần hạ tầng (`IObjectPoolStore`, `AddControllers()`, `ILogAction`) đúng 1 lần qua `TryAdd*`. |
| **`ValidateOnBuild` / `ValidateScopes`** | Kiểm định đồ thị DI lúc dựng host | Cờ của .NET Host giúp phát hiện sớm service chưa đăng ký hoặc lỗi sai phạm vi vòng đời trước khi nhận traffic. |
