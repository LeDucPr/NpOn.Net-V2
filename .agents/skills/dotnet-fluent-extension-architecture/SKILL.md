---
name: dotnet-fluent-extension-architecture
description: "Quy chuẩn kiến trúc và thiết kế Fluent Extension (.Method()) chuẩn .NET 10 cho NpOn.Net-V2: phân loại AddNpOn*/With*/UseNpOn*/MapNpOn*, liên kết IOptions<T> + ValidateOnStart, tách Host/SDK (Microsoft.NET.Sdk vs Sdk.Web), hợp đồng dễ đọc cho Junior, chống DI ngược/phình to và bảo toàn Dynamic IL Emit + Zero-Allocation."
---

# Kỹ Năng Kiến Trúc Fluent Extension Chuẩn `.NET 10` (`Fluent Extension Architecture Skill`)

Kỹ năng này thiết lập chuẩn mực bắt buộc khi thiết kế, tái cấu trúc và kiểm định các **Fluent Extension Methods** (*Phương thức mở rộng gọi chuỗi liên tiếp*) trong `Common/Applications/**`, `Common/Extensions/**`, `Controllers/**`, và `MicroServices/**` của **NpOn.Net-V2**.

> **Tham chiếu mẫu vàng nội bộ & chuẩn Microsoft .NET:**
> - [NpOnSagaServiceCollectionExtensions.cs](../../../Common/Saga/NpOn.Saga/Plugins/NpOnSagaServiceCollectionExtensions.cs) (`AddNpOnSaga().WithPostgreSqlOutbox().WithPostgreSqlInbox().WithResilientRabbitMq()`; các gói provider của `NpOn.Saga` cũng hỗ trợ thêm các hàm ủy quyền `UsePostgresOutbox()`, `UseClickHouseBinaryAudit()`, `UseResilientRabbitMq()`)
> - `https://learn.microsoft.com/en-us/dotnet/core/extensions/options` (`IOptions<T>`, `ValidateDataAnnotations`, `ValidateOnStart`)
> - `https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection-guidelines` (Side-effect-free `Add*`, `TryAdd*`, `ValidateScopes`, `ValidateOnBuild`)

---

## 1. Phân Loại Fluent Extension (Fluent Extension Taxonomy)

Mọi API đăng ký dịch vụ, cấu hình pipeline và ánh xạ endpoint **BẮT BUỘC** tuân theo quy ước tiền tố theo đúng kiểu nhận (`this` parameter):

| Kiểu nhận (`Receiver Type`) | Tiền tố bắt buộc | Giá trị trả về | Ví dụ chuẩn trong `NpOn.Net-V2` |
| :--- | :--- | :--- | :--- |
| `IServiceCollection` | **`AddNpOn{Feature}`** | `IServiceCollection` hoặc `INpOn{Feature}Builder` | `services.AddNpOnData().AddPostgres(...)`, `services.AddNpOnSaga()` |
| **Fluent Sub-Builder** (`INpOn*Builder`) | **`With{SubFeature}`** *(chuẩn chung; riêng `ISagaPluginBuilder` hỗ trợ thêm các hàm ủy quyền `Use*` như `UsePostgresOutbox()`, `UseClickHouseBinaryAudit()`)* | `INpOn{Feature}Builder` | `.WithReadReplicas(...)`, `.WithObjectPool<T>(100)`, `.WithPostgreSqlOutbox()` / `.WithPostgreSqlInbox()` (hoặc `.UsePostgresOutbox()`, `.UseClickHouseBinaryAudit()`) |
| `IApplicationBuilder` / `WebApplication` | **`UseNpOn{Middleware}`** | `IApplicationBuilder` / `WebApplication` | `app.UseNpOnTokenValidation()`, `app.UseTrackerGatewayLogging()` |
| `IEndpointRouteBuilder` | **`MapNpOn{Endpoints}`** | `IEndpointRouteBuilder` | `app.MapNpOnHealthEndpoints()`, `app.MapTrackerClientMetrics()` |

### Quy tắc bất biến khi viết `Add*` và `With*`
1. **Cấm đặt tên `Use*` trên `IServiceCollection`:** Không bao giờ tạo `services.UseCorsDefaultMode()`, `services.UseDefaultAuthenticationMode()`, hay `services.UseTokenValidatorDefaultMode()`. Phải đổi sang `AddNpOn*` (giữ `[Obsolete("Use AddNpOn* instead.")]` forwarder nếu test seam hoặc caller cũ vẫn đang tham chiếu trong giai đoạn chuyển tiếp).
2. **Thiết kế Sub-Builder sạch:** `INpOn*Builder` chỉ giữ `IServiceCollection Services { get; }` (và tùy chọn `IConfiguration? Configuration { get; }`), cài đặt bởi lớp `internal sealed`.
3. **Đồng bộ, không tác dụng phụ, hỗ trợ gọi lại (Idempotent):**
   - `Add*` và `With*` **CHỈ** đăng ký vào DI container, chạy đồng bộ hoàn toàn, trả về ngay lập tức.
   - **Cấm tuyệt đối:** `.GetAwaiter().GetResult()`, `.Result`, `.Wait()`, `services.BuildServiceProvider()`, `Directory.CreateDirectory(...)`, hoặc `Console.WriteLine(...)` bên trong `Add*`/`With*`.
   - Dùng `TryAddSingleton` / `TryAddScoped` / `TryAddEnumerable` cho các dịch vụ lõi dùng chung để tránh ghi đè hoặc nhân đôi đăng ký (ví dụ `IObjectPoolStore`, `ILogAction`).
4. **Hành vi mặc định trong ví dụ chuỗi gọi chuẩn:**
   ```csharp
   builder.Services
       .AddNpOnPostgres(options => options.ConnectionNumber = 100)
       .WithReadReplicas(options => options.AddReplica(replicaConn))
       .WithObjectPool<PostgresResultSetWrapper>(poolSize: 100);
   ```

---

## 2. Liên Kết Options, Thứ Tự Ưu Tiên Cấu Hình & Kiểm Định Khởi Động

1. **Options Pattern (`IOptions<T>` / `IOptionsMonitor<T>`) & Startup Validation (*Kiểm định cấu hình lúc khởi động*):**
   - Ràng buộc cấu hình bằng POCO/Options class (hoặc `record` options cho dữ liệu bất biến thuần cấu hình) kết hợp `.AddOptions<TOptions>().Bind(configuration.GetSection(...)).ValidateDataAnnotations().ValidateOnStart()`.
   - Luôn hỗ trợ tham số `Action<TOptions>? configure = null` để caller hoặc unit test ghi đè tường minh bằng code.
2. **Bảo toàn thứ tự ưu tiên cấu hình (`Configuration Precedence`):**
   - Duy trì cơ chế nạp `appsettings.yaml` trước rồi tới `EnvironmentVariables` của `CommonProgram` (để biến môi trường trong Kubernetes/Docker luôn ghi đè được cấu hình file).
   - **Không ghi đè tham số caller truyền trực tiếp:** Nếu caller truyền `connectionString` hoặc `connectionNumber` vào `AddNpOnPostgres(...)`, giữ nguyên giá trị caller (chỉ dùng `??=` khi giá trị caller rỗng/null).
   - **Giá trị mặc định an toàn (`> 0`):** Không bao giờ để `AsDefaultInt()` trả về `0` cho kích thước pool kết nối (`connectionNumber`), `PreAllocate(...)` của `IObjectPoolStore`, hoặc `DnsResolverFactory` refresh interval; luôn áp dụng ngưỡng mặc định an toàn (ví dụ `100` cho pool kết nối, `>= 1` cho `PreAllocate`, `>= 15s` cho DNS refresh).
3. **Cấm `GetAppSettingConfig()` tĩnh trong service/middleware mới:**
   - Tuyệt đối không gọi `EApplicationConfiguration.*.GetAppSettingConfig()` bên trong constructor hoặc hot-path xử lý request của các service/middleware mới hoặc vừa tái cấu trúc (ngăn **Global Mutable State** *Trạng thái tĩnh thay đổi toàn cục* gây nhiễu giữa các bài test song song).
   - Chỉ cho phép đọc `EApplicationConfiguration` tại tầng adapter tương thích ở lúc bind khởi động nếu caller cũ chưa truyền `IConfiguration`.
4. **Kiểm định DI lúc dựng Host (`ValidateOnBuild` & `ValidateScopes`):**
   - Mọi host (`Controllers/NpOn.SSO`, `AccountService`, `QueryService`, `TrackerService`) **BẮT BUỘC** vượt qua kiểm tra `ValidateScopes = true` và `ValidateOnBuild = true` trong môi trường `Development` để phát hiện tức thì thiếu đăng ký hoặc **Captive Dependency** (*Phụ thuộc bị giam cầm vòng đời*).

---

## 3. Tách Biệt Host & SDK (Host & SDK Separation)

1. **Cấm `Microsoft.NET.Sdk.Web` trên thư viện lớp trong `Common/`:**
   - Toàn bộ class library dưới `Common/Applications/**` và `Common/Extensions/**` (`<OutputType>Library</OutputType>`) **BẮT BUỘC** dùng `<Project Sdk="Microsoft.NET.Sdk">`.
   - Chỉ khai báo `<FrameworkReference Include="Microsoft.AspNetCore.App" />` tại đúng project thực sự sử dụng kiểu ASP.NET Core / Kestrel / HTTP; tuyệt đối không kéo `tusdotnet` vào host hoặc thư viện chỉ chạy gRPC.
   - Khi chuyển `.csproj` từ `Sdk.Web` sang `Microsoft.NET.Sdk`, luôn kiểm tra tính tương thích của `Directory.Build.targets` (`IsPackable`), `build-common.ps1` (đóng gói NuGet feed), và `run.ps1` (publish container).
2. **Tách Host gRPC Microservice gọn nhẹ khỏi HTTP Gateway Host:**
   - **Gateway / BFF Host** (`HttpCommonProgram` cho `Controllers/NpOn.SSO`): Bao gồm MVC Controllers, Cookie/JWT Auth, CORS, Rate Limiter, ForwardedHeaders, Gateway Logging middleware, gRPC Clients, và giữ nguyên `GuidEmptyAsNullConverter` + `JsonIgnoreCondition.WhenWritingNull` trên JSON serializer.
   - **gRPC Microservice Host** (`AccountService`, `QueryService`, `TrackerService`, `MigrationService`): Chỉ dùng host gRPC tối giản (HTTP/2 gRPC + HTTP/1 `/metrics` + UDAL/Broker adapters) — **KHÔNG** gọi `AddControllers()`, **KHÔNG** kéo `tusdotnet`, **KHÔNG** nạp Cookie Auth, CORS hay ForwardedHeaders dư thừa.
3. **Các bất biến Host & Test Seams bắt buộc bảo toàn:**
   - Giữ nguyên `UseGrpcServerAuth(..., protectAllNonAnonymousEndpoints: !UseControllers)` trên các gRPC microservice.
   - Giữ nguyên root probe `MapGet("/", () => appName).AllowAnonymous()` và cơ chế mở 2 cổng Kestrel (HTTP/2 gRPC + HTTP/1 `/metrics`).
   - Giữ nguyên hoặc nâng cấp sạch các điểm nối kiểm thử (**Test Seams** *Điểm nối kiểm thử*): `CommonProgram.ResolveAndValidateInterServiceSecret`, `ConfigureDefaultRateLimiter`, `RateLimitPolicyAuthStrict`, `RateLimitPolicyApiDefault` (`SecurityHardeningTests`), `ResilientGrpcInterceptor` (`GrpcProtoExportAndResilienceTests`), và `ContextService`/`AuthenService`/`PermissionService` (`PermissionSelfHealingTests`).

---

## 4. Hợp Đồng Dễ Đọc Cho Lập Trình Viên Junior (Junior Readability Contract)

Mã nguồn của các extension và host phải để lập trình viên **Junior** (*Lập trình viên mới vào nghề*) đọc một lượt từ trên xuống dưới là hiểu ngay:

- **Guard Clauses (*Mệnh đề kiểm tra biên đầu hàm*):** Dùng `ArgumentNullException.ThrowIfNull(services);` và `ArgumentException.ThrowIfNullOrWhiteSpace(...)` ngay đầu mọi extension method.
- **Độ sâu lồng ghép tối đa $\le 3$ & Early Return (*Thoát hàm sớm*):** Không lồng `if` trong `if` nhiều tầng; kiểm tra điều kiện tắt (`if (!options.Enabled) return builder;`) và thoát sớm.
- **Không dùng tham số `out` trong chuỗi Fluent DI:** Loại bỏ hoàn toàn mẫu `AddDefaultKestrelListenConfig(out protocols)`; thay bằng cấu hình qua Options (`AddNpOnKestrel(options => ...)`).
- **Bảo toàn Stack Trace & Kỷ luật xử lý lỗi:** Luôn dùng `throw;` (tuyệt đối cấm `throw e;`), đúng mức log (`LogWarning` gọi `logger.LogWarning`, không nhân đôi `LogError`), không dùng toán tử `&` trên `bool` (phải dùng `&&`).
- **Tài liệu XML & Kiểu định kiểu mạnh:** Mọi `public` extension method, options class và builder interface phải có `/// <summary>...</summary>` súc tích; dùng **Strongly-Typed Enums** (*Kiểu liệt kê định kiểu mạnh*) với `[Display(Name = "...")]` tiếng Anh thay cho **Magic Numbers** (*Con số ma thuật vô nghĩa*).
- **Vệ sinh mã nguồn:** File-scoped namespaces, Allman braces, `sealed` trên lớp cụ thể, không `Console.WriteLine`, không câu chữ/comment thiếu chuyên nghiệp.

---

## 5. Hàng Rào Chống Phình To, Chống DI Ngược & Bảo Toàn Hot-Path

### 5.1 Chống DI Ngược (**Anti-Reverse-DI** — *Chống đảo ngược phụ thuộc*)
- `Common/**` **TUYỆT ĐỐI KHÔNG** tham chiếu `MicroServices/*` hay `Controllers/*` (kể cả gói định nghĩa nghiệp vụ như `NpOn.Account.Proto`, `NpOn.AccountEnum`, `NpOn.ShareAccountConstant` trong `NpOn.TokenValidatorExtUse`).
- Mọi tính năng bảo mật/phiên dùng chung (như `Common/Platform/NpOn.Security.Jwt`) chỉ định nghĩa **Ports** (*Cổng giao tiếp trừu tượng*) trung lập (`IAuthenticationSessionClient`, `IPermissionControllerSyncClient`, `SecurityClaimConstants`), còn adapter gRPC cụ thể (`AccountGrpcSessionClient`, `AccountGrpcPermissionSyncClient`) đặt tại `Controllers/NpOn.SSO`.
- Không dùng **Service Locator Anti-Pattern** (*Phản mẫu Bộ định vị dịch vụ* — truyền `IServiceProvider` vào service nghiệp vụ để gọi `GetRequiredService<T>()`).
- Không để rò rỉ driver DB vào service không sử dụng (ví dụ tách bộ phân giải tham số đa engine cho `QueryService` qua Port thay vì kéo `MySqlConnector` vào `NpOn.QueryService.csproj`).

### 5.2 Chống Phình To & Lỗi Âm Thầm (**Anti-Bloat**)
- Không gọi `services.AddControllers()` hai lần; không tồn tại hai bản `ILogAction`/`LogAction` trùng lặp khác namespace.
- Không khởi tạo `new RabbitMqConnection(...)` hay `new InterServiceCertificateService(...)` bên ngoài DI factory lambda `(sp => ...)` làm mất quyền quản lý `Dispose()` của container.
- Không khởi tạo `new JwtSecurityTokenHandler()` trên mỗi HTTP request trong `ContextService`; tái sử dụng validator và `IOptionsMonitor<T>`.
- Trong middleware xác thực/phân quyền (`TokenValidationMiddleware`, `PermissionValidationMiddleware`), không trả về im lặng HTTP `200` khi thiếu principal hoặc cấu hình endpoint bất hợp lệ — phải trả rõ `401`/`403` hoặc chuyển tiếp `next(context)` đúng thiết kế.

### 5.3 Bảo Toàn Hot-Path (**Dynamic IL Emit** & **Zero-Allocation**)
> [!IMPORTANT]
> **BẤT BIẾN HIỆU NĂNG `AGENTS.md` §3 & §10:**
> - **TUYỆT ĐỐI KHÔNG** tắt, bỏ qua, hoặc thay thế **Dynamic IL Emit** (*Sinh mã trung gian IL động lúc chạy* — `DynamicMethod` trong `DynamicObjectMapper`, `PostgresMappingExtensions`, `JsonModeWithCache`, `CompiledSagaMetadata`, `BulkDomainRowExtractor`) bằng Reflection (`PropertyInfo.SetValue` / `Type.GetProperty`).
> - Bảo toàn cân bằng **IL Evaluation Stack** (*Ngăn xếp đánh giá lệnh IL*) và cache delegate trong `WrapperCacheStore`.
> - Giữ nguyên cơ chế **Zero-Allocation** (*Không cấp phát bộ nhớ rác*): `ArrayPool<object?>.Shared`, `IObjectPoolStore`, `[LoggerMessage]`.
> - Giữ an toàn **DTO Immutability** (*Tính bất biến DTO*): dùng `record` cho Options/Result DTO mới, nhưng **KHÔNG** ép chuyển các `*RModel` / `NpOnBaseGrpcObject` / Entity đang được IL Emit ánh xạ sang `record` trừ khi đã kiểm chứng qua toàn bộ bài test `DynamicObjectMapper`, `FieldMap` và `ProtobufRoundTrip`.

---

## 6. Danh Sách Kiểm Chứng Trước Khi Chấp Thuận (Verification Checklist)

- [ ] Toàn bộ `IServiceCollection` extension mới/sửa đều bắt đầu bằng `AddNpOn*` (không `Use*`, không `out` param).
- [ ] Sub-builder dùng `With*` trả về `INpOn*Builder`, đăng ký đồng bộ, idempotent (`TryAdd*`), không I/O chặn luồng.
- [ ] Options dùng `IOptions<T>` + `ValidateDataAnnotations()` + `ValidateOnStart()`, giữ ưu tiên `appsettings.yaml` + EnvVar và tham số tường minh của caller.
- [ ] Không có `<Project Sdk="Microsoft.NET.Sdk.Web">` trên library dưới `Common/`; gRPC host không kéo MVC/CORS/`tusdotnet`.
- [ ] `ValidateOnBuild = true` và `ValidateScopes = true` pass trên cả 4 host (`SSO`, `AccountService`, `QueryService`, `TrackerService`).
- [ ] `.\build-common.ps1 -Force`, `dotnet build NpOnV2.sln -c Release`, `ArchitectureComplianceTests` và `.\run-harness.ps1 -DetailedDebug` (`OpsPerSec > 10,000`, `Gen2 == 0`) đạt 100%.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Anti-Reverse-DI** | Chống đảo ngược phụ thuộc | Nguyên tắc cấm tầng lõi `Common/` tham chiếu ngược lên `MicroServices/*` hoặc `Controllers/*`. |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI khi dịch vụ `Singleton` giữ tham chiếu `Scoped` hoặc `IDisposable` `Transient`, gây rò rỉ hoặc lỗi đồng thời. |
| **Configuration Precedence** | Thứ tự ưu tiên cấu hình | Quy tắc nạp `appsettings.yaml` trước rồi tới biến môi trường (EnvVars) và tham số truyền tay để đảm bảo khả năng ghi đè khi deploy. |
| **DTO Immutability** | Tính bất biến của đối tượng truyền tải | Sử dụng `record` với `init` cho Options/Result DTO mới, đồng thời bảo vệ các `*RModel` đang map bằng IL Emit. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Kỹ thuật dùng `DynamicMethod` sinh mã ánh xạ tốc độ native C#, tuyệt đối không thay bằng Reflection trên hot-path. |
| **Early Return** | Thoát hàm sớm | Kết thúc ngay phương thức khi điều kiện không thỏa hoặc tính năng bị tắt để giữ code phẳng dễ đọc. |
| **Fluent Extension Methods** | Phương thức mở rộng gọi chuỗi liên tiếp | Các hàm mở rộng `AddNpOn*`/`With*`/`UseNpOn*`/`MapNpOn*` trả về chính builder hoặc container để nối chuỗi `.Method()` tự nhiên. |
| **Global Mutable State** | Trạng thái tĩnh thay đổi toàn cục | Biến `static` bị ghi đè khi chạy (như cache cấu hình tĩnh hoặc logger tĩnh), phá vỡ cô lập giữa các host và bài test song song. |
| **Guard Clauses** | Mệnh đề kiểm tra biên đầu hàm | Các lệnh kiểm tra đầu vào ngay đầu phương thức (`ArgumentNullException.ThrowIfNull`) giúp bắt lỗi sớm và giảm lồng ghép. |
| **IL Evaluation Stack** | Ngăn xếp đánh giá lệnh IL | Ngăn xếp của CLR khi phát sinh mã IL; bắt buộc giữ cân bằng push/pop để tránh lỗi `InvalidProgramException`. |
| **Junior Readability** | Độ dễ đọc cho lập trình viên mới | Tiêu chuẩn cấu trúc code phẳng ($\le 3$ cấp), tên rõ nghĩa, có XML `<summary>` để lập trình viên mới đọc hiểu nhanh. |
| **Magic Numbers** | Con số ma thuật vô nghĩa | Số nguyên trần dùng làm trạng thái hoặc cấu hình mà không thông qua Strongly-Typed Enum hoặc hằng số có tên. |
| **Options Pattern** | Mẫu cấu hình định kiểu mạnh | Đóng gói cấu hình vào lớp/record Options qua `IOptions<T>` và kiểm định bằng `ValidateOnStart()`. |
| **Ports** | Cổng giao tiếp trừu tượng | Interface đặt tại tầng trung lập `Common/` để tách nghiệp vụ khỏi triển khai gRPC/DB cụ thể ở tầng ngoài. |
| **Service Locator Anti-Pattern** | Phản mẫu Bộ định vị dịch vụ | Truyền `IServiceProvider` vào logic nghiệp vụ để tự resolve phụ thuộc, làm ẩn hợp đồng constructor và khó kiểm thử. |
| **Startup Validation** | Kiểm định cấu hình lúc khởi động | Bật `ValidateOnStart()`, `ValidateOnBuild`, `ValidateScopes` để phát hiện thiếu cấu hình hoặc lỗi DI ngay khi app khởi chạy. |
| **Strongly-Typed Enum** | Kiểu liệt kê định kiểu mạnh | Enum mang tên rõ nghĩa kèm `[Display(Name = "...")]` bằng tiếng Anh thay thế hoàn toàn cho số nguyên trần. |
| **Test Seams** | Điểm nối kiểm thử | Các thành viên công khai hoặc forwarder `[Obsolete]` được giữ ổn định để bộ unit/security test tiếp tục kiểm chứng an toàn. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Tối ưu hot-path bằng `ArrayPool<T>`, `IObjectPoolStore`, `[LoggerMessage]` để duy trì `GC Gen2 = 0`. |
