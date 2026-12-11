# Báo Cáo Đánh Giá Chuyên Sâu: Kiến Trúc Quan Sát Grafana/ClickHouse, Ranh Giới Hệ Thống & Dependency Injection Cho `NpOn.Net-V2`

- **Trạng thái tài liệu:** Hoàn tất nghiên cứu & đề xuất thiết kế (Chỉ đọc mã nguồn sản phẩm — không chỉnh sửa `.cs`/`.csproj`/cấu hình runtime).
- **Repository tham chiếu (Chỉ đọc):** `D:\LeDucPr\facare-aiot-backend` (nhánh `dev`, HEAD `bcaee0c1`).
- **Repository mục tiêu:** `d:\LeDucPr\NpOn.Net-V2` (nhánh `driver`, HEAD `d199070`, .NET 10).
- **Quy chuẩn tham chiếu:** `AGENTS.md`, `bilingual-glossary-documentation/SKILL.md`, `service-sso-gateway/SKILL.md`, `service-tracker/SKILL.md`.

---

## Tóm Tắt Điều Hành (Executive Summary — Pyramid Conclusion)

1. **Hướng đi đúng hay sai?** Mô hình dịch vụ thu thập nhật ký tập trung (**Centralized Telemetry Service** — *Dịch vụ thu thập và xử lý telemetry tập trung*) như `HCare.TrackerService` / `NpOn.TrackerService` kết hợp đường ống 3 phân vùng không chặn (**Non-Blocking 3-Partition Pipeline** — *Đường ống 3 phân vùng bất đồng bộ không chặn*), **ClickHouse** dạng cột (`system_log` + `mv_system_log_1m_stats`), **Prometheus** và **Loki/Grafana** là **hướng đi kiến trúc hoàn toàn đúng** cho hệ sinh thái Microservices hiệu năng cao.
2. **Tại sao không nên sao chép nguyên xi cách nối DI của `facare-aiot-backend`?** Dù `facare-aiot-backend` (`dev` @ `bcaee0c1`) sở hữu bộ 3 trụ cột quan sát (**3-Pillar Observability** — *Quan sát 3 trụ cột Logs–Metrics–Traces*) rất giàu tính năng và tương quan mạnh qua `TraceContext` (`TraceId` + `CorrelationId`), hệ thống này mắc **2 lỗi đảo ngược ranh giới nghiêm trọng** (`Common/` phụ thuộc ngược vào `MicroServices/Tracker/` buộc phải build 3 pha, và toàn bộ Microservices kế thừa `Controllers/.../CommonProgram`), kèm các lỗi **DI Side-Effects** (*Hiệu ứng phụ trong DI*) như biến tĩnh toàn cục `TraceContext.RegisterChannelLogSink`, gán trạng thái sau resolve (`LoggerInterceptor.Host = url`), delegate bất đồng bộ không `await` (`RegistrationAction`), và sự cố hồi quy (**Regression**) do commit `4965738e` ghi đè `6d0ecd31`.
3. **Thực trạng `NpOn.Net-V2` (`driver` @ `d199070`) đang ở đâu?** `NpOn.Net-V2` đã tách sạch được hai sự đảo ngược ranh giới trên (`NpOn.TrackerLogAppExtUse` chỉ phụ thuộc hợp đồng `Protos/NpOn.Tracker.Proto`; `HttpCommonProgram` nằm tại `Common/Applications/NpOn.CommonHttpApplication`; `Controllers/` sạch hoàn toàn **DB Driver**), đồng thời giữ nguyên chuẩn **Dynamic IL Emit** (*Sinh mã trung gian IL động lúc chạy*), `ObjectPoolStore` và **CPM** (*Quản lý gói tập trung*). Tuy nhiên, đường ống telemetry mới chỉ nối vào `Controllers/NpOn.SSO`, thiếu `TraceContext` + `TrackerClientMetrics`, thiếu lan truyền header `X-Trace-Id`/`X-Correlation-Id` qua gRPC, và tồn tại **5 lỗi lệch cấu hình/schema nghiêm trọng** trên manifests/model (`40003` vs `40013` `/metrics`, bind `127.0.0.1`, SQL Grafana `minute_bucket`/`log_count`, `IsStartAsync: false`, `SystemLogRModel.cs:34` khai báo dư thuộc tính `string? ProcessUid` không map bên cạnh `Guid? ProcessUId` đã kế thừa từ `BaseTrackerRModelFromGrpcTable`).
4. **Phương án đề xuất cho `NpOn.Net-V2`:** Áp dụng mô hình **Clean Telemetry Port + Composition Root DI + Dual-Tier Resilience** (*Cổng telemetry sạch + DI tại gốc lắp ghép + Chịu lỗi hai tầng*). Không bắn thẳng RabbitMQ từ mọi nơi trong logic nghiệp vụ, cũng không chỉ `try/catch` nuốt lỗi rồi đẩy ra log thường làm mất dấu trên ClickHouse; thay vào đó: nghiệp vụ chỉ gọi Port `ITelemetryLogPublisher` / `ILogger` (`[LoggerMessage]`), ngữ cảnh chảy qua `Activity.Current` / `AsyncLocal` (`TraceContext` không có callback tĩnh toàn cục), gRPC `PushLogs` qua `BoundedChannel` làm đường chính, kết hợp **Circuit Breaker** (*Bộ ngắt mạch*) + **Local WAL/NDJSON Fallback Sink** (*Bộ ghi dự phòng dạng NDJSON cục bộ*) + tùy chọn **Kafka/RabbitMQ DLQ** chỉ gắn tại tầng **Composition Root / Infrastructure Adapter** (*Gốc lắp ghép / Bộ chuyển đổi hạ tầng*). Toàn bộ 25 cột (24 cột ghi + 1 cột `MATERIALIZED event_date`) của `system_log`, 8 cột `mv_system_log_1m_stats`, các metric Prometheus và trường truy vết tương quan được bảo toàn **100% tương thích** với `facare-aiot-backend`.

---

## Phần 1 (R1) — Phân Tích Chuyên Sâu `facare-aiot-backend` (`dev` @ `bcaee0c1`)

### 1.1 Lịch sử 10 Commit Trọng Yếu Liên Quan Đến Grafana, ClickHouse, DI & Ranh Giới

| Commit Hash | Thời gian (UTC+7) | Tác giả | Nội dung thay đổi & Dấu ấn kỹ thuật xác thực |
| :--- | :--- | :--- | :--- |
| `38cca1e5` | 2026-12-08 07:54:37 | `LeDucPr` | `remake` — Khởi tạo `HCare.ClickHouseExtCm`, `HCare.ClickHouseFactory`, `HCare.ClickHouseAppExtUse`, `HCare.TrackerLogAppExtUse`, `MicroServices/Tracker/*`, `EClickHouseDbType`, và các khóa `EApplicationConfiguration` (`IsUseClickhouse`, `ClickhouseConnectionString`, `ClickhouseConnectionNumber`, `IsUseTrackerLog`, `TrackerServiceUrl`). |
| `076a6f6d` | 2026-12-08 11:03:28 | `LeDucPr` | `infras cp dev + prod (single infras)` — Tạo `KubernetesInfra/{dev,product}/` (`00-namespace.yaml` .. `08-grafana.yaml`) và `TrackerLogMetrics.cs` trong `HCare.TrackerService`. |
| `3dfa199a` | 2026-12-08 13:07:07 | `LeDucPr` | `add tracker name` — Thêm `EApplicationConfiguration.TrackerServiceName`, `TrackerClientMetrics.cs`, `TrackerLoggerProvider.cs`, log khởi động `"Service.Started"` trong `TrackerLogBackgroundFlusher.cs`, `MapHCareServiceMetrics()`, cấu hình scrape targets Prometheus cho toàn bộ 11 service. |
| `d25cf924` | 2026-12-08 16:35:16 | `LeDucPr` | `prometheus` — Cập nhật cấu hình `KubernetesInfra/{dev,product}` (`01-redis.yaml`, `02-rabbitmq.yaml`, `04-prometheus.yaml`, `08-grafana.yaml`, `README.md`). |
| `50752d85` | 2026-12-10 09:31:56 | `LeDucPr` | `remake log` — Thêm `Common/Extensions/HCare.CommonMode/TraceContext.cs` (409 dòng), `TracingRabbitMqProducer.cs`, `TrackedRabbitMqConsumer.cs`, `TrackerLogChannelPublisher.OnChannelLogEvent`, `LoggerMode.TraceContextLogEnricher`, lan truyền header trong `LoggerInterceptor`, chuyển 12 consumer RabbitMQ sang kế thừa `TrackedRabbitMqConsumer<T>`, tái thiết kế 2 dashboard Grafana (`hcare-tracker-logs-dashboard.json`, `hcare-pod-logs-dashboard.json`). |
| `8937979b` | 2026-12-10 09:56:51 | `LeDucPr` | `log add` — Bổ sung `SystemLog.NormalizeIncomingUtc` (`SystemLog.cs:66-79`) và `ClickHouseDriver.NormalizeDateTimesForBulkCopy` chống lệch múi giờ `-7h` khi container chạy `TZ=Asia/Ho_Chi_Minh`; cập nhật bộ lọc `service_name` trên Grafana thành `splitByChar(',', '${service_name:csv}')`. |
| `06e9eca7` | 2026-12-10 10:51:52 | `LeDucPr` | `err format` — Dọn dẹp các dòng trùng lặp lỗi biên dịch trong `Common/Infrastructures/HCare.ClickHouseExtCm/Connections/ClickHouseDriver.cs:114-127,215`. |
| `6d0ecd31` | 2026-12-10 11:13:31 | `LeDucPr` | `inspect` — Mở rộng regex trong `SensitiveDataMasker`; thêm `TryReadSafeRequestBodyAsync` (giới hạn 32 KB / 3072 ký tự), xử lý WebSocket `101` (`isWebSocket`) và phân loại `isSlow -> ETrackerLogCategory.Performance` trong `TrackerGatewayLoggingMiddleware` & `TrackerGrpcLoggingInterceptor`; thêm `TraceContext.SetAccountId` tại `TokenValidationMiddleware.cs:94-100`; thêm Panel 14 (`Request chậm >= 2s`) và điều kiện `status_code != 101` trên Grafana. |
| `4965738e` | 2026-12-10 14:09:10 | `VanLam` | `Sanitize errors and add trace-aware logging` — Thêm `EErrorCodeExtensions`, `HCareBusinessException`, `GlobalExceptionMiddleware`, `TraceId` trên `CommonApiResponse`/`MobileCommonResponseApi`, `TraceContext.MarkSystemError()`, log lỗi `ModelState` trong `CommonProgram.cs`. **Sự cố hồi quy (Regression):** Ghi đè `TrackerGatewayLoggingMiddleware.cs` và `TrackerGrpcLoggingInterceptor.cs`, làm mất hoàn toàn `TryReadSafeRequestBodyAsync`, `isWebSocket` (HTTP `101`) và phân loại `isSlow -> ETrackerLogCategory.Performance` từ `6d0ecd31`. |
| `298356e5` | 2026-12-10 14:31:57 | `VanLam` | `Sanitize system errors in API responses` — Thay thế thông báo ngoại lệ thô bằng mã khóa đa ngôn ngữ và gắn `TraceId` xuyên suốt `MobileCommonResponseApi`, `CommonController`, `MobileCommonController`, `SagaTransactionBuilder`, `ExternalNotificationWorker`. |

---

### 1.2 Sơ Đồ Kiến Trúc Đường Ống Quan Sát 3 Trụ Cột (`facare-aiot-backend`)

```text
[1] HTTP Request ──► TrackerGatewayLoggingMiddleware (Controllers/.../CommonProgram.cs:347)
                     ├─ Bỏ qua /healthz, /metrics, Content-Type: application/grpc
                     ├─ TraceContext.StartScope(ActivityKind.Server, traceparent, X-Trace-Id, X-Correlation-Id/X-Request-Id)
                     ├─ Gán context.TraceIdentifier + Response Headers (X-Trace-Id, X-Correlation-Id, X-Request-Id)
                     ├─ TokenValidationMiddleware.cs:94-100 -> TraceContext.SetAccountId("UserName (Guid)")
                     ├─ GlobalExceptionMiddleware / CommonController / CommonService / CommonApiResponse -> TraceContext.MarkSystemError(...)
                     └─ finally: TrackerClientMetrics.TrackHttpRequest(...) + ITrackerLogPublisher.TryPublish(ETrackerLogType.HttpGateway)

[2] gRPC Call ─────► Client: LoggerInterceptor (HCare.CommonGrpcCall/LoggerInterceptor.cs:134-169)
                     ├─ Tiêm metadata: traceparent, x-trace-id, x-correlation-id, x-account-id, Authorization, caller-*
                     └─ Ghi log ILogger Information/Error cục bộ
                 ──► Server: TrackerGrpcLoggingInterceptor (CommonProgram.cs:192)
                     ├─ Bỏ qua ITrackerLogService (chống đệ quy tự log chính mình, dòng 24)
                     ├─ TraceContext.StartScope(ActivityKind.Server, ...)
                     └─ finally: TrackerClientMetrics.TrackGrpcRequest(...) + TryPublish(ETrackerLogType.GrpcService)

[3] RabbitMQ ──────► Producer: TracingRabbitMqProducer (CommonProgram.cs:211; SenderService/Program.cs:93)
                     ├─ Chụp TraceContext.CaptureSnapshot(), tiêm traceparent/x-trace-id/x-correlation-id/x-account-id vào @event.Headers
                     └─ TraceContext.EmitChannelLog("RMQ PUBLISH <Queue>") -> TrackerLogChannelPublisher.OnChannelLogEvent (LogType=System)
                 ──► Consumer: TrackedRabbitMqConsumer<T> (Account/Crm/Sender consumers — 12 lớp)
                     ├─ Đọc headers từ RabbitMqDeliveryContext.Current (fallback x-saga-id)
                     ├─ TraceContext.StartScope(ActivityKind.Consumer, ...)
                     └─ Phát TraceContext.EmitChannelLog("RMQ CONSUME <Queue>") (OK hoặc FAILED + JsonMode.ToJson(message))

[4] ILogger ───────► LoggerMode.UserLoggerDefaultMode (CommonProgram.cs:136) -> Serilog (Console + logs/app-.txt) + TraceContextLogEnricher
                 ──► TrackerLoggerProvider (TrackerLogAppExtensions.cs:23)
                     ├─ Bắt >= Warning (loại trừ TrackerLogAppExtUse, Grpc.Net.Client, System.Net.Http.HttpClient)
                     └─ TrackerClientMetrics.TrackAppLog(...) + TryPublish(ETrackerLogType.System, Category=Infrastructure)
                 ──► Promtail DaemonSet (/var/log/pods/<ns>_*/*/*.log) ──► Loki (:3100) ──► Grafana

[5] Transport ─────► TrackerLogChannelPublisher (3 BoundedChannels: Error=10k, Warning=10k, Normal=50k; FullMode=DropOldest)
                 ──► TrackerLogBackgroundFlusher (BackgroundService)
                     ├─ Tạo GrpcChannel(TrackerServiceUrl) trực tiếp -> ITrackerLogService.PushLogs (bỏ qua LoggerInterceptor)
                     ├─ Sự kiện khởi động: "Service.Started"
                     ├─ Micro-batch: Error(200/250ms), Warning(500/500ms), Normal(2000/1000ms)
                     └─ RpcDeadline=3s; khi lỗi: 30s circuit-breaker cooldown (bỏ batch âm thầm + LogWarning giới hạn tần suất)

[6] Ingestion ─────► HCare.TrackerService (Port 40013 HTTP/2 gRPC; Port 40023 HTTP/1.1 /metrics & /metrics/json)
                     ├─ TrackerLogService.PushLogs -> TrackerLogPartitionedQueue (Error=10k, Warning=10k, Normal=50k; DropOldest)
                     ├─ TrackerLogBatchWriterService (3 vòng lặp tách biệt) -> SystemLog.FromCommand(cmd)
                     └─ SystemLogStorageAdapter.BulkInsertAsync -> ClickHouseFactoryWrapper.BulkCopy (IL Emit BulkDomainRowExtractor)
                         └─ ClickHouseDriver.BulkInsertAsync -> ClickHouseBulkCopy (RowBinary HTTP :8123) -> hcare_tracker.system_log
```

---

### 1.3 Phân Tích Chi Tiết Ranh Giới Tầng & Cơ Chế Gắn Kết DI (`facare-aiot-backend`)

#### A. Các vi phạm ranh giới dự án (Layer Boundary Inversions)
1. **Đảo ngược phụ thuộc `Common/` → `MicroServices/Tracker`:**
   - File `Common/Applications/ApplicationExtensions/HCare.TrackerLogAppExtUse/HCare.TrackerLogAppExtUse.csproj:19-22` tham chiếu trực tiếp 4 dự án thuộc tầng MicroService: `HCare.TrackerDefinition`, `HCare.TrackerEnum`, `HCare.TrackerService.Contract`, và `HCare.ITrackerService`.
   - Hệ quả trực tiếp: `build-common.ps1:77-134` mất khả năng biên dịch tầng `Common/` độc lập và buộc phải tách thành **3 pha DAG** (Pha 1: Common nền tảng trừ `HCare.TrackerLogAppExtUse`; Pha 2: các Contract/Domain/Interface của Microservices; Pha 3: quay ngược lại build `HCare.TrackerLogAppExtUse`).
2. **Đảo ngược phụ thuộc `MicroServices/` → `Controllers/` (`CommonProgram`):**
   - `Controllers/Applications/HCare.CommonWebApplication/HCare.CommonWebApplication.csproj:21-27` kéo theo `JwtBearer`, `Serilog.*`, `tusdotnet`, `HCare.CommonGrpcContract`, `HCare.RabbitMqExtMs`, `HCare.CommonGrpcCall`, `HCare.IAccountService`, `HCare.TrackerLogAppExtUse`.
   - Toàn bộ 6 Microservices (`AccountService/Program.cs:40`, `CrmService/Program.cs:33`, `GeneralService/Program.cs:25`, `MultilingualismService/Program.cs:33`, `SenderService/Program.cs:28`, `TrackerService/Program.cs:12`) đều kế thừa `Controllers.Applications.HCare.CommonWebApplication.CommonProgram`! Riêng `HCare.TrackerService.csproj:24` khai báo trực tiếp `<ProjectReference Include="..\..\..\..\Controllers\Applications\HCare.CommonWebApplication\HCare.CommonWebApplication.csproj" />`.
   - Hậu quả: các Microservice nội bộ gánh thêm MVC Controllers, Cookie/JWT Auth, DataProtection key-ring (`/home/app/.aspnet/DataProtection-Keys`), CORS, và middleware của Web Gateway (dù `TrackerService` phải tắt một phần bằng `EnableAuthServices => false`).
3. **Nhúng tầng RabbitMQ & Telemetry vào `CommonWebApplication`:**
   - `TracingRabbitMqProducer` và `TrackedRabbitMqConsumer` nằm trong `Controllers/Applications/HCare.CommonWebApplication/Services/`, ép `AccountService`, `CrmService` và `SenderService` dính chặt vào thư viện Gateway chỉ để gắn **Distributed Tracing** (*Truy vết phân tán*) cho RabbitMQ.
4. **Điểm đạt chuẩn tại Gateway:**
   - Kiểm tra toàn bộ `Controllers/` bằng `git grep`: **0** tham chiếu C# hoặc `.csproj` tới `Npgsql`, `SqlConnection`, `ClickHouse`, hoặc `Cassandra` (chỉ còn sót các dòng `COPY` cũ trong `Controllers/*/Dockerfile`).

#### B. Bản đồ đăng ký DI & các khuyết tật DI phát hiện được

| Thành phần / Vị trí | Service / Implementation | Vòng đời (Lifetime) | Vấn đề kiến trúc / DI phát hiện |
| :--- | :--- | :--- | :--- |
| `TrackerLogAppExtensions.cs:21` | `ITrackerLogPublisher` → `TrackerLogChannelPublisher` | `Singleton` | **Hidden Static Side-Effect**: Constructor gọi `TraceContext.RegisterChannelLogSink(OnChannelLogEvent)` (`TrackerLogChannelPublisher.cs:40`), ghi đè delegate tĩnh `_channelLogSink` toàn tiến trình — xung đột ngay khi chạy nhiều `WebApplicationFactory` trong test song song. |
| `SharedGrpcClientResolver.cs:17,95-97,117-119` | `LoggerInterceptor` | `Transient` | **Post-Resolution Mutable State & Web Coupling**: Resolve `LoggerInterceptor` rồi gán tay `i.Host = url`; đồng thời `HCare.CommonGrpcCall` phụ thuộc vào `IHttpContextAccessor?` (`Microsoft.AspNetCore.Http`). |
| `SharedGrpcClientResolver.cs:13,19` | `RegistrationAction` (`Func<IServiceCollection, string, Task>?`) | Đăng ký Startup | **Fire-and-Forget Async Delegate**: Gọi delegate trả về `Task` trong hàm đồng bộ mà không `await`. |
| `SenderService/Program.cs:91-93` | `RabbitMqProducer`, `IRabbitMqProducer` → `TracingRabbitMqProducer` | `Singleton` | **Duplicate Registration**: Đăng ký lặp lại chính xác cấu hình đã có trong `CommonProgram.cs:209-211`. |
| `TrackerLogService.cs` & `MultilingualismService/Program.cs:138` | `ILogger<CommonService>` & `MapGet("/")` | `Transient` / Endpoint | **Sai danh mục logger & Copy-paste bug**: `TrackerLogService` tiêm `ILogger<CommonService>` thay vì `ILogger<TrackerLogService>`; `MultilingualismService` map `/` trả về chuỗi `"HCare.AccountService"`. |
| `TrackerLogAppExtensions.cs:19-27` | `TrackerPipelineOptions`, `TrackerClientMetrics`, `TrackerGrpcLoggingInterceptor`, `TrackerLoggerProvider`, `TrackerLogBackgroundFlusher` | `Singleton` / `HostedService` | Cấu hình tách tốt qua `FromAppSettings()`, nhưng `TrackerLogBackgroundFlusher` tự tạo `GrpcChannel(TrackerServiceUrl)` thô thay vì đi qua `AddConnectService` / chuẩn hóa factory. |

---

### 1.4 Đánh Giá Thẳng Thắn Điểm Mạnh, Điểm Yếu & Rủi Ro Hệ Thống (`facare-aiot-backend`)

#### Điểm mạnh (Strengths)
- **Đường ống không chặn & chịu lỗi mở (Zero-Blocking & Fail-Open)**: `TrackerLogChannelPublisher` (`BoundedChannel`) + `TrackerLogBackgroundFlusher` (deadline `3s` + `30s` ngắt mạch) bảo đảm API nghiệp vụ không bao giờ bị treo hoặc ném lỗi dù `TrackerService` hay ClickHouse ngừng hoạt động.
- **Tối ưu ghi OLAP cực cao**: `TrackerService` tách 3 phân vùng ưu tiên (`Error` 200/250ms, `Warning` 500/500ms, `Normal` 2000/1000ms) và ghi xuống ClickHouse bằng **Dynamic IL Emit** (`BulkDomainRowExtractor`) + `ClickHouseBulkCopy` (`RowBinary` qua HTTP `:8123`), đồng thời commit `8937979b` đã xử lý triệt để lỗi lệch `-7h` của `DateTimeKind` dưới `TZ=Asia/Ho_Chi_Minh`.
- **Chuỗi tương quan (Correlation) liền mạch**: `TraceContext` bắc cầu đầy đủ HTTP → gRPC → RabbitMQ → Serilog/Loki → `CommonApiResponse.TraceId`, giúp kỹ sư vận hành bấm 1 lần trên Grafana để truy xuất toàn bộ dấu vết.

#### Điểm yếu & Rủi ro vận hành nghiêm trọng (Weaknesses & Risks)
1. **Rủi ro mất log khi quá tải, sự cố mạng hoặc Rolling Deploy:**
   - Cả phía client (`TrackerLogChannelPublisher`) lẫn phía server (`TrackerLogPartitionedQueue`) đều dùng hàng đợi RAM thuần `DropOldest` **cho cả kênh `Error` và `Warning`** và **không có bất kỳ cơ chế ghi đĩa dự phòng (Disk Spill / WAL)** nào. Khi `TrackerService` mất kết nối quá 30 giây hoặc kênh đầy, log lỗi bị vứt bỏ âm thầm.
   - `TrackerLogBatchWriterService` bên trong `HCare.TrackerService` **không thực hiện xả phần tử còn tồn (`DrainRemainingAsync`)** trong `StopAsync`, dẫn đến mất toàn bộ batch đang nằm trong RAM mỗi lần Kubernetes rolling update Pod `TrackerService`.
2. **Hồi quy trực tiếp từ commit `4965738e` (ghi đè `6d0ecd31`):**
   - Việc gộp code thiếu kiểm soát đã xóa mất `TryReadSafeRequestBodyAsync`, xử lý WebSocket HTTP `101`, và phân loại `isSlow -> ETrackerLogCategory.Performance`. Trong khi đó, Dashboard Grafana Panel `12` và `14` vẫn truy vấn `status_code != 101` và `category = 3`, khiến các request chậm bị đổ nhầm vào `severity_bucket = 2` (Warning) làm nhiễu cảnh báo vận hành.
3. **Thiếu độ đo Latency P95/P99 trên Prometheus & thiếu cấu trúc Span cây:**
   - `TrackerClientMetrics` chỉ xuất `duration_ms_sum` và `duration_ms_count` (không có Histogram buckets), nên Prometheus chỉ tính được trung bình cộng (`mean`), mù hoàn toàn trước **Tail Latency** (*Độ trễ đuôi P95/P99*).
   - `TraceContext.CurrentSpanId` tồn tại ở runtime nhưng `TrackerLogAddCommand` và bảng `system_log` **không có cột `span_id` / `parent_span_id`**, khiến không thể dựng biểu đồ thác nước (**Trace Waterfall**) cha–con khi một API gọi nhiều microservice song song.
4. **Bất nhất gắn `TraceId` ở Mobile Gateway & lỗ hổng che giấu bí mật:**
   - `MobileCommonResponseApi.SetFail(Exception)` và `SetFail(string?, EErrorCode)` (`MobileCommonResponseApi.cs:90-135,223-268`) bỏ sót `AttachTraceIdIfSystemError()`, và `MobileCommonController.HandlerException` bỏ sót `TraceContext.MarkSystemError(...)`.
   - `SensitiveDataMasker` chỉ khớp chuỗi JSON có ngoặc kép (`"otp":"1234"`), bỏ lọt bí mật dạng số (`"otp":123456`), chuỗi JSON đã escape (`\"password\":\"...\"`), và chuỗi `Bearer <jwt>` lọt trong exception message.
   - `system_log` dùng `ReplacingMergeTree(created_at)` với khóa UUIDv7 duy nhất nhưng Grafana không bao giờ query `FINAL`, gây chi phí merge khử trùng lặp không cần thiết so với `MergeTree()`.

---

## Phần 2 (R2) — Đánh Giá Baseline `NpOn.Net-V2` & Trả Lời 3 Câu Hỏi Kiến Trúc Cốt Lõi

### 2.1 Đánh Giá Hiện Trạng `NpOn.Net-V2` (`driver` @ `d199070`)

#### Những nền tảng đã làm đúng chuẩn (Cần giữ vững)
- **Tách sạch phụ thuộc `Common` → `Tracker`:** `Common/Applications/ApplicationExtensions/NpOn.TrackerLogAppExtUse/NpOn.TrackerLogAppExtUse.csproj:17` chỉ tham chiếu `Protos/NpOn.Tracker.Proto/NpOn.Tracker.Proto.csproj` (**Schema-First gRPC**), hoàn toàn không kéo `MicroServices/Tracker/*` vào `Common/` và không cần build 3 pha như `facare-aiot-backend`.
- **Tách `HttpCommonProgram` khỏi `Controllers/`:** `HttpCommonProgram` nằm tại `Common/Applications/NpOn.CommonHttpApplication/HttpCommonProgram.cs` (không nằm trong `Controllers/`), giữ ranh giới `Controllers/` không bị Microservices tham chiếu ngược.
- **Tuân thủ tuyệt đối `AGENTS.md`:** `Controllers/NpOn.SSO` có **0** tham chiếu DB Driver (`Npgsql`, `ClickHouse`, `Cassandra`, `Redis`); **CPM** (`Directory.Packages.props`) đạt chuẩn 100% không có `Version="..."` trong `.csproj`; **Dynamic IL Emit**, `ObjectPoolStore` (`PreAllocate`), `IndexerMode` UUIDv7 và Strongly-Typed Enums (`TrackerPipelineConstants.cs`, `ETrackerLogType.cs`) được giữ nguyên vẹn.
- **Shutdown Drain tốt hơn `facare`:** Cả `TrackerLogBackgroundFlusher.cs:106,140-169` (`DrainRemainingAsync`) lẫn `TrackerLogBatchWriterService.cs:43,74-93` đều có logic xả hàng đợi còn tồn khi nhận `stoppingToken`.

#### Các lỗ hổng, trôi dạt (Drift) và lỗi đã xác thực trong `NpOn.Net-V2`
1. **Độ phủ dịch vụ mới chỉ dừng ở Gateway (`NpOn.SSO`):** Chỉ `Controllers/NpOn.SSO/Program.cs:63,113` gọi `AddTrackerLogPipeline()` và `UseTrackerGatewayLogging()`. `GeneralService` và `MigrationService` chưa nối Tracker; `AccountService/Program.cs:68,135-139` có đăng ký `TrackerLogProtoServiceClient` và `AddZeroMqMultiClients` nhưng **không hề tiêm hay gọi** ở bất kỳ service nào.
2. **Đứt gãy tương quan gRPC & thiếu `TraceContext` chuẩn hóa:**
   - `TrackerLogAppExtensions.cs:33-38` chỉ gắn `TrackerGrpcLoggingInterceptor` vào `GrpcClientFactoryOptions` (`InterceptorScope.Client`), chưa gắn vào `GrpcServiceOptions` (server-side) của các microservice.
   - `SharedGrpcInterceptor.WriteCallHeaders` (`SharedGrpcInterceptor.cs:19-41`) chỉ chuyển tiếp `caller-npon-ss` và `authorization`, không chuyển tiếp `X-Trace-Id` / `X-Correlation-Id` / `X-Account-Id`. `TrackerGrpcLoggingInterceptor` cũng không tiêm `X-Trace-Id`/`X-Correlation-Id` vào outbound metadata.
   - Chưa có lớp `TraceContext` thống nhất (W3C `traceparent` + `CorrelationId` dạng `HC-...`/`NP-...` + `MarkSystemError()` + `TraceContextLogEnricher` cho Serilog), và `CommonApiResponse` (`CommonApiResponse.cs:9-109`) chưa có trường `TraceId`.
3. **Microservices vẫn kéo thừa MVC & `tusdotnet` qua `HttpCommonProgram`:** `AccountService`, `GeneralService`, `MigrationService`, `TrackerService` đều kế thừa `HttpCommonProgram` (`HttpCommonProgram.cs:22` gọi `services.AddControllers()` vô điều kiện dù các service đặt `UseControllers => false`, và `NpOn.CommonHttpApplication.csproj:12,19` kéo theo `JwtBearer`, `tusdotnet`).
4. **Lệch Enum & thiếu `TrackerClientMetrics`:** `TrackerPipelineConstants.cs:23-70` định nghĩa `ETrackerPipelineCategory` (`1=GatewayHttpRequest .. 8=BackgroundJob`) và `ETrackerPipelineLogLevel` (`[Flags] byte`), khác hẳn bảng mã `facare` (`0..5`, `2..5`) và hoàn toàn thiếu `TrackerClientMetrics` (không có `/metrics` trên `NpOn.SSO`, `Account`, `General`, `Migration`).
5. **5 Lỗi Drift triển khai & Schema trên `TrackerService` / Kubernetes / Grafana:**
   - **Lỗi 1 — Chết Prometheus Scrape:** `TrackerService/Program.cs:77-90` mở `/metrics` trên `MetricsPort` = **`40013` (`HttpProtocols.Http1`)** còn `40003` là **`HttpProtocols.Http2`-only**; nhưng `monitoring-stack.yaml:29` và `tracker-service.yaml:17,24-26,49,57` scrape cổng **`40003`**, đồng thời `tracker-service.yaml:68` bind `ASPNETCORE_URLS=http://127.0.0.1:40003` (loopback, chặn mọi scrape từ ngoài Pod!).
   - **Lỗi 2 — Hỏng Query Panel 12 Grafana:** `npon-tracker-logs-dashboard.json:433` truy vấn `minute_bucket` và `sum(log_count)` trên `mv_system_log_1m_stats`, trong khi `init_tables_clickhouse.sql:49,53` định nghĩa là `bucket_minute` và `total_count`.
   - **Lỗi 3 — Thiếu `TrackerServiceUrl` trong Compose/K8s:** `sso-controller.yaml` và `account-service.yaml` không truyền biến môi trường `TrackerServiceUrl`, khiến các Pod mặc định gọi về `http://localhost:40003`.
   - **Lỗi 4 — ClickHouse không tự khởi tạo bảng:** `TrackerService/appsettings.yaml:39` đặt `IsStartAsync: false`, vô hiệu hóa `HostingApp` chạy `init_tables_clickhouse.sql`.
   - **Lỗi 5 — Dư thừa thuộc tính trên `SystemLogRModel`:** `BaseTrackerRModelFromGrpcTable` (`BaseTrackerRModelFromGrpcTable.cs:12,14,24,26`) đã khai báo và ánh xạ sẵn `CreatedAt -> "created_at"` (`DateTime64(3)`) và `ProcessUId -> "process_uid"` (`Nullable(UUID)`) qua `BaseFieldMapper()` (đã được `SystemLog.cs:51,56` đọc trực tiếp). Tuy nhiên `SystemLogRModel.cs:34` lại khai báo thêm một thuộc tính `string? ProcessUid` (`[ProtoMember(25)]`) dư thừa, không có trong `FieldMap`. Cần xóa `string? ProcessUid` tại `SystemLogRModel.cs:34` để tránh trùng lặp với `Guid? ProcessUId` kế thừa, đồng thời giữ nguyên `EventDate -> "event_date"` (cột `Date` `MATERIALIZED`) tách biệt với `CreatedAt` kế thừa (`DateTime64(3)`).
6. **Không có fallback chống mất log khi `TrackerService` / ClickHouse gặp sự cố:** `TrackerLogBackgroundFlusher.cs:205-212` bắt exception rồi vứt bỏ batch; `ClickHouseKafkaTrackerLogSink.cs:52-73` cũng chỉ tăng counter `npon_tracker_logs_dropped_total` nếu ClickHouse lỗi (và `IsUseKafka: false` mặc định).

---

### 2.2 Trả Lời Rõ Ràng 3 Vấn Đề Kiến Trúc Cốt Lõi

#### Câu hỏi (a): Một service ghi log tập trung (`NpOn.TrackerService`) có phải là hướng đi đúng hay không, và ranh giới trách nhiệm nên đặt ở đâu?

**Khẳng định: CÓ — là hướng đi kiến trúc đúng đắn và tối ưu nhất**, nhưng với một điều kiện bắt buộc: **`NpOn.TrackerService` phải đóng vai trò Telemetry Ingestion & OLAP Sink (Cổng tiếp nhận & ghi OLAP chuyên biệt), tuyệt đối không biến thành nơi chứa logic nghiệp vụ hay phụ thuộc ngược của `Common/`.**

Lý do kỹ thuật:
- **Cô lập kết nối ClickHouse & tối ưu Bulk Copy:** ClickHouse đạt thông lượng tối đa khi ghi lô lớn (**Micro-batching** *Gom lô nhỏ*, `200..5000` dòng qua `ClickHouseBulkCopy` Native RowBinary) chứ không phải từng câu `INSERT` rời rạc từ 10 service. Gom qua `NpOn.TrackerService` giúp kiểm soát tập trung số lượng kết nối qua `SemaphoreSlim`, bộ nhớ `ObjectPoolStore`, và **Dynamic IL Emit** (`BulkDomainRowExtractor`), đồng thời đảm bảo `Controllers/NpOn.SSO` giữ nguyên **0 DB Driver**.
- **Áp dụng đúng chuẩn `ETrackerQueryCode` qua `GeneralService`:** Như quy định trong `service-tracker/SKILL.md`, mọi truy vấn đọc ClickHouse của `SystemLogStorageAdapter` đi qua `GeneralService` (`FldMasterProtoService`), tách biệt đường ghi tốc độ cao (**Write Path**) khỏi đường đọc quản trị (**Read Path**).

**Ma trận Ranh giới Trách nhiệm Chuẩn (Exact Layer Boundaries):**

| Tầng / Thành phần | Trách nhiệm ĐƯỢC PHÉP (Allowed) | Điều TUYỆT ĐỐI CẤM (Prohibited) |
| :--- | :--- | :--- |
| **`Controllers/NpOn.SSO`** (Gateway / BFF) | Tiếp nhận HTTP/1.1 (`:14023`) & Public gRPC (`:15023`); khởi tạo/xác thực `TraceId`, `CorrelationId`; thực thi JWT/RBAC; ghi log qua `TrackerGatewayLoggingMiddleware` & `ITelemetryLogPublisher`; che giấu bí mật (`SensitiveDataMasker`); trả `TraceId` trong `CommonApiResponse`. | Tham chiếu bất kỳ DB Driver nào (`ClickHouse.Client`, `Npgsql`, `Cassandra`, `Redis`); tham chiếu `MicroServices/Tracker/*` nội bộ; gọi `RabbitMQ.Client` trực tiếp trong Controller. |
| **`Common/`** (`CommonApplication`, `NpOn.TrackerLogAppExtUse`, `NpOn.CommonGrpcCall`) | Chứa **Telemetry Port** (`ITelemetryLogPublisher`, `ITelemetryFallbackSink`), `TraceContext` (`Activity.Current` + `AsyncLocal`), `SensitiveDataMasker`, `TrackerClientMetrics`, `TrackerLogChannelPublisher`, `TrackerLogBackgroundFlusher`, gRPC Interceptors (`Client` + `Server`), và chỉ phụ thuộc **Schema-First Contract** (`NpOn.Tracker.Proto`). | Tham chiếu ngược vào `MicroServices/*` (kể cả `TrackerServiceDomain`, `TrackerEnum`) hay `Controllers/*`. Không dùng callback tĩnh toàn cục (`RegisterChannelLogSink`) gây xung đột container. |
| **`MicroServices/*`** (`Account`, `General`, `Migration`) | Sinh log nghiệp vụ/cảnh báo qua `ILogger<T>` (`[LoggerMessage]`) hoặc `ITelemetryLogPublisher`; lan truyền `TraceContext` qua gRPC Server Interceptor & Kafka/RabbitMQ message headers; giữ `CommonProgram` gọn nhẹ (không kéo MVC/CORS/Cookie Auth/tusdotnet). | Hardcode URL/client `ClickHouse`; gửi log trực tiếp tới DB; trộn lẫn logic nghiệp vụ với mã hạ tầng transport của broker. |
| **`MicroServices/Tracker`** (`NpOn.TrackerService`) | Nhận lô qua `TrackerLogProtoService` (`:40003` HTTP/2); đệm 3 phân vùng (`Error`/`Warning`/`Normal`) có `DrainRemainingAsync` khi tắt Pod; ghi batch qua `IClickHouseFactoryWrapper` + tùy chọn Kafka 3 topic (`npon.logs.*`); xuất `/metrics` (`:40013` HTTP/1.1) + `/metrics/json`; truy vấn đọc qua `GeneralService` (`ETrackerQueryCode`). | Kế thừa `HttpCommonProgram` (kéo MVC/Cookie/JWT/tusdotnet); nuốt mất lô `Error` khi ClickHouse chậm mà không đẩy ra DLQ/WAL dự phòng; trả lỗi hoặc block caller trong `PushLogs`. |

---

#### Câu hỏi (b): Cách nối DI như trong `facare-aiot-backend` có phù hợp cho hệ thống phân tách ranh giới chặt chẽ không?

**Khẳng định: KHÔNG phù hợp.** Nếu bê nguyên mẫu DI của `facare-aiot-backend` vào `NpOn.Net-V2`, hệ thống sẽ phá vỡ nguyên tắc **Inward Dependency Rule** (*Phụ thuộc hướng tâm*) và **Pure DI Composition Root** (*Gốc lắp ghép thuần khiết*) vì **6 khuyết tật cụ thể phải bác bỏ**:

1. **Đảo ngược phụ thuộc ép build 3 pha (`Common` → `MicroServices/Tracker`):** `HCare.TrackerLogAppExtUse` tham chiếu trực tiếp `HCare.TrackerService.Contract`, `HCare.TrackerEnum`, `HCare.ITrackerService`. Trong `NpOn.Net-V2`, **bắt buộc** giữ nguyên hướng phụ thuộc sạch: `NpOn.TrackerLogAppExtUse` chỉ phụ thuộc `Protos/NpOn.Tracker.Proto` (hoặc một contract trừu tượng dùng chung trong `Common`).
2. **Tất cả Microservice kế thừa `Controllers/.../CommonProgram`:** Làm rò rỉ lớp Web Gateway (`JwtBearer`, `tusdotnet`, `AddControllers()`, DataProtection, ForwardedHeaders) vào các gRPC Worker/Microservice. Trong `NpOn.Net-V2`, cần tách dứt điểm `GrpcMicroserviceProgram` (kế thừa `CommonProgram` thuần không có MVC/Cookie/`tusdotnet`) khỏi `HttpCommonProgram` (chỉ dành cho `Controllers/NpOn.SSO` và các BFF).
3. **Biến tĩnh toàn cục trong Constructor DI (`TraceContext.RegisterChannelLogSink`):** `TrackerLogChannelPublisher` sửa biến static `_channelLogSink` ngay khi được DI container khởi tạo. Đây là **Global Mutable State Anti-Pattern** (*Phản mẫu trạng thái tĩnh có thể thay đổi toàn cục*) — làm hỏng tính cô lập của integration test song song và vi phạm DI thuần khiết. Thay vào đó, mọi consumer của channel log (RabbitMQ/Kafka/BackgroundJob) phải tiêm `ITelemetryLogPublisher` hoặc sử dụng `System.Diagnostics.DiagnosticListener` / `ActivitySource` gắn theo scope/DI container.
4. **Đột biến trạng thái sau resolve (`i.Host = url`) & gán `Func<..., Task>` không `await`:** `SharedGrpcClientResolver` trong `facare` vừa mutate thuộc tính `Host` trên `Transient` `LoggerInterceptor`, vừa gọi `RegistrationAction` bất đồng bộ mà bỏ rơi `Task`. `NpOn.Net-V2` phải truyền cấu hình thông qua `IOptionsMonitor<T>` / factory parameter bất biến ngay lúc đăng ký.
5. **Tạo kênh gRPC thô ngoài DI (`new GrpcChannel(url)` trong `TrackerLogBackgroundFlusher`):** Làm mất khả năng áp dụng chung chính sách Load Balancing (`DnsResolverFactory`), KeepAlive, Retry, Inter-Service Auth (mTLS/JWT/ServiceMesh) và TLS của `SharedGrpcClientResolver`. `NpOn.Net-V2` đã làm đúng hơn ở điểm dùng `AddProtoConnectService<TrackerLogProtoServiceClient>`, chỉ cần đảm bảo client đẩy log tự đánh dấu skip trên `TrackerGrpcLoggingInterceptor` (như dòng `343-345` hiện tại) để chống đệ quy.
6. **Đăng ký trùng lặp & tiêm sai kiểu (`SenderService` trùng `TracingRabbitMqProducer`; `TrackerLogService` tiêm `ILogger<CommonService>`):** `NpOn.Net-V2` hiện vẫn còn lỗi `TrackerLogService(ILogger<CommonService> logger)` (`TrackerLogService.cs:10`) — cần chuẩn hóa để inject `ILogger<TrackerLogService>` (hoặc lớp con truyền lên `base(logger)` bằng `ILogger` không generic hoặc generic đúng kiểu service thực thi).

---

#### Câu hỏi (c): Phân tích Đánh đổi (Trade-off) Giữa Các Mô Hình Gửi Log & Phương Án Đề Xuất Cho `NpOn.Net-V2`

##### Bảng So Sánh Đánh Đổi 3 Phương Án Kiến Trúc

| Tiêu chí đánh giá | Phương án 1: Bắn thẳng lên RabbitMQ từ bất kỳ đâu trong Services/Controllers | Phương án 2: DI Pipeline + đẩy gRPC, `try/catch` fallback ra `ILogger`/Console/File (Mô hình hiện tại của `facare` & `NpOn` sơ khai) | Phương án 3 (Đề xuất cho `NpOn.Net-V2`): **Clean Telemetry Port + Composition Root DI + Dual-Tier Resilience** |
| :--- | :--- | :--- | :--- |
| **Ranh giới hệ thống (Boundaries)** | **Vi phạm nặng.** Bắt buộc `Controllers/NpOn.SSO` và mọi lớp nghiệp vụ phụ thuộc vào `RabbitMQ.Client` / cấu hình exchange/routing key. Khó kiểm soát **Backpressure** (*Áp lực ngược*) từ Gateway. | **Khá tốt** (nếu `Common` chỉ dùng `.proto`). Tuy nhiên nếu viết thiếu kỷ luật như `facare`, dễ kéo ngược `Common` → `Tracker` hoặc trộn DI Gateway vào Microservice. | **Chuẩn sạch 100%.** Nghiệp vụ & Middleware chỉ biết `ITelemetryLogPublisher` + `TraceContext` (`Activity.Current`). Toàn bộ transport (gRPC/Kafka/WAL) gắn tại **Composition Root** (`Program.cs`) qua `AddTrackerLogPipeline()`. |
| **Độ trễ trên Hot-Path & Zero-Allocation** | Rủi ro nghẽn thread hoặc tạo nhiều allocation JSON serialize trên luồng request khi gọi `BasicPublish` đồng bộ/channel lock. | **Rất nhanh** (`ChannelWriter.TryWrite` lock-free trong RAM). | **Tối đa (`Zero-Allocation` trên hot-path).** Kết hợp `[LoggerMessage]`, `BoundedChannel` (`TryWrite`), `ArrayPool<T>` và giữ nguyên **Dynamic IL Emit** ở `ClickHouseDriver` (`Gen2 = 0`). |
| **Rủi ro mất log trên ClickHouse khi `TrackerService` sập / quá tải** | Trung bình–Thấp (nhờ queue RabbitMQ bền vững nếu persistent), nhưng **đứt gãy nếu RabbitMQ sập** và tạo vòng lặp đệ quy nếu việc log lỗi RabbitMQ lại bắn tiếp vào RabbitMQ. | **Cao (Mất vĩnh viễn trên ClickHouse).** `TrackerLogBackgroundFlusher` bắt exception, ghi 1 dòng `LogWarning` ra console/file rồi **xóa sạch batch** (tối đa 500–2000 bản ghi/lần); log rơi vào Loki dạng text rời, mất khỏi biểu đồ ClickHouse/Grafana! | **Cực thấp (Gần như 0% mất log `Error`/`Warning`).** Tầng 1: `BoundedChannel` + gRPC `PushLogsAsync` + Circuit Breaker. Tầng 2: Khi gRPC/ClickHouse sập, kích hoạt `ITelemetryFallbackSink` ghi **NDJSON WAL** có xoay vòng trên đĩa (mang đủ 25 cột (24 cột ghi + 1 cột `MATERIALIZED event_date`) + `TraceId`) hoặc đẩy vào **Kafka/RabbitMQ DLQ** (chỉ bật ở Adapter) để replay lại ClickHouse khi hồi phục, đồng thời tăng metric `npon_service_tracker_fallback_total`. |
| **Tương quan `TraceId` & Khả năng tìm kiếm** | Dễ phân mảnh nếu mỗi chỗ tự build JSON format riêng. | Tốt nhờ gom qua `TrackerGatewayLoggingMiddleware` và `SystemLog` 25 cột (24 cột ghi + 1 cột `MATERIALIZED event_date`). | **Tuyệt đối đồng nhất 100%.** Chuẩn hóa tại 1 điểm `TraceContext` + `TrackerTelemetryRecord`, dù đi qua gRPC → ClickHouse hay fallback NDJSON → Loki/Replay vẫn giữ nguyên 100% schema. |
| **Độ phức tạp bảo trì & kiểm thử** | Thấp ban đầu nhưng rối rắm về lâu dài khi muốn đổi broker (RabbitMQ → Kafka/OTel) phải sửa khắp nơi. | Thấp, nhưng khó test song song nếu dùng biến tĩnh như `facare`. | Trung bình hợp lý (tách Port/Adapter rõ ràng); dễ mock `ITelemetryLogPublisher` trong unit test và kiểm định tự động qua `run-harness.ps1` / `NetArchTest`. |

##### Thiết Kế Kiến Trúc Đề Xuất Chi Tiết Cho `NpOn.Net-V2`

```text
┌────────────────────────────────────────────────────────────────────────────────────────┐
│ LAYER 1: Controllers/NpOn.SSO (Gateway - Zero DB Drivers) & MicroServices (GrpcProgram)│
│  • HttpCommonProgram (chỉ Gateway/BFF)   vs   GrpcMicroserviceProgram (chỉ Services)   │
│  • HTTP Middleware: TrackerGatewayLoggingMiddleware (khôi phục Body 32KB + WS 101 +    │
│    Performance >= 2s từ commit 6d0ecd31)                                               │
│  • gRPC Client + Server: TrackerGrpcLoggingInterceptor (gắn cả Client & Server) +      │
│    SharedGrpcInterceptor chuyển tiếp traceparent, X-Trace-Id, X-Correlation-Id, X-Acc  │
│  • Broker Trace (tại Common/Messaging): TracingRabbitMq/Kafka decorator thuần Port     │
│  • App Logs: [LoggerMessage] + Serilog TraceContextLogEnricher                         │
└───────────────────────────────────────────┬────────────────────────────────────────────┘
                                            │ Gọi Port thuần (không static callback!)
                                            ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│ LAYER 2: Common/Applications/ApplicationExtensions/NpOn.TrackerLogAppExtUse            │
│  (Chỉ phụ thuộc NpOn.Tracker.Proto & CommonMode — KHÔNG phụ thuộc MicroServices/*)     │
│  • TraceContext (Activity.Current + AsyncLocal<TraceState>, không singleton sink tĩnh) │
│  • SensitiveDataMasker (vá bypass số nguyên, escaped JSON, Bearer token)               │
│  • TrackerClientMetrics (10 metrics npon_service_* + Histogram P95/P99 + Exemplars)    │
│  • TrackerLogChannelPublisher:                                                         │
│      - Error (cap 10k, Wait/Fallback) | Warning (cap 10k) | Normal (cap 50k, DropOldest)│
│  • TrackerLogBackgroundFlusher + Circuit Breaker (30s) + DrainRemainingAsync (3s):     │
│      ├─ [Primary] gRPC PushLogsAsync ──► NpOn.TrackerService (:40003 HTTP/2)           │
│      └─ [Fallback Sink - gắn tại Composition Root khi circuit mở hoặc Drop]:           │
│           1) Local Rolling NDJSON WAL (/var/log/npon-telemetry-wal/*.ndjson)           │
│              (Promtail đọc ngay lên Loki + Replay Worker đẩy bù vào ClickHouse)       │
│           2) Tùy chọn Kafka/RabbitMQ DLQ Adapter nếu môi trường bật IsUseKafka=true     │
└───────────────────────────────────────────┬────────────────────────────────────────────┘
                                            │ gRPC HTTP/2 (:40003) / Metrics HTTP/1.1 (:40013)
                                            ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│ LAYER 3: MicroServices/Tracker/Service/NpOn.TrackerService                             │
│  • TrackerLogProtoGrpcService (:40003) -> TrackerLogPartitionedQueue (3 kênh)          │
│  • TrackerLogBatchWriterService (có DrainRemainingAsync khi StopAsync)                 │
│  • ClickHouseKafkaTrackerLogSink:                                                      │
│      ├─ ClickHouseBulkCopy (IL Emit BulkDomainRowExtractor, Zero-Allocation)           │
│      ├─ Khi ClickHouse lỗi: Retry exponential backoff (2 lần) -> Kafka `npon.logs.*`   │
│      │  hoặc Local Disk Spill WAL + tăng `npon_tracker_logs_dropped_total`             │
│  • SystemLogStorageAdapter (Read Path): Truy vấn qua GeneralService (ETrackerQueryCode)│
│  • Kestrel Binding: ListenAnyIP(40003, Http2) + ListenAnyIP(40013, Http1 /metrics)     │
└────────────────────────────────────────────────────────────────────────────────────────┘
```

##### Khuyến Nghị Gói & Thư Viện (Mức Thiết Kế, Tuân Thủ `Directory.Packages.props` CPM)
Trong `Directory.Packages.props` hiện tại của `NpOn.Net-V2` đã có sẵn `Serilog` (`4.3.0`), `Serilog.AspNetCore` (`9.0.0`), `ClickHouse.Client` (`7.14.0`), `Confluent.Kafka` (`2.12.0`), `RabbitMQ.Client` (`7.1.2`), `Grpc.AspNetCore` (`2.64.0`), `protobuf-net.Grpc.*` (`1.1.1`/`1.2.2`). Ở mức thiết kế, khuyến nghị đánh giá bổ sung (chỉ thêm version vào `Directory.Packages.props` khi triển khai):
1. **`OpenTelemetry.Extensions.Hosting` + `OpenTelemetry.Instrumentation.AspNetCore` + `OpenTelemetry.Instrumentation.GrpcNetClient`** (hoặc dùng trực tiếp `System.Diagnostics.ActivitySource` có sẵn trong .NET 10 BCL): Chuẩn hóa `Activity.Current` W3C `traceparent` xuyên suốt HTTP/2 gRPC không cần viết tay phân tích header dễ lỗi.
2. **`Polly.Core`** (tùy chọn cho `TrackerLogBackgroundFlusher` / `ClickHouseKafkaTrackerLogSink`): Thay thế logic `try/catch` thô bằng `ResiliencePipeline` có sẵn **Circuit Breaker** (*Bộ ngắt mạch*) + jittered backoff siêu nhẹ. *(Lưu ý: chỉ dùng ở background flusher/sink, tuyệt đối không gắn lên hot-path mapping của UDAL).*
3. **`NetArchTest.Rules`** (chỉ trong `Test/NpOn.Core.Tests`): Bổ sung **Architecture Fitness Tests** (*Kiểm thử thể lực kiến trúc*) tự động chặn mọi rò rỉ DI, DB driver vào `Controllers/`, hay phụ thuộc ngược `Common/` → `MicroServices/` trong Giai đoạn 1 của `run-harness.ps1`.
4. **Không cần thêm thư viện JSON/Reflection mới** cho mapping ClickHouse hay Prometheus: giữ nguyên **Dynamic IL Emit** (`BulkDomainRowExtractor`), `System.Text.Json` source-gen/node và lock-free `Interlocked`/`StringBuilder` trong `TrackerLogMetrics` để bảo toàn `Gen2 = 0`.

---

## Phần 3 (R2) — Bảng Đối Chiếu 1:1 Toàn Bộ Dữ Liệu Đầu Ra (100% Parity Matrix)

### 3.1 Bảng Đối Chiếu 1:1 Toàn Bộ 25 Cột (24 Cột Ghi + 1 Cột `MATERIALIZED event_date`) Bảng `system_log` (ClickHouse)

**Thông số bảng:**
- **Database:** `hcare_tracker` (`facare`) ↔ `np_on_db` (`NpOn.Net-V2`, cần giữ nhất quán giữa `docker-compose`, `01-databases/clickhouse.yaml` và `monitoring-stack.yaml`).
- **Engine:** `ReplacingMergeTree(created_at)` (Khuyến nghị tối ưu trong `NpOn.Net-V2`: cân nhắc giữ `ReplacingMergeTree(created_at)` để bảo toàn 100% DDL parity hoặc chuyển sang `MergeTree()` khi không cần deduplicate theo `id` UUIDv7 để giảm chi phí background merge).
- **PartitionBy:** `PARTITION BY (toYYYYMM(created_at), severity_bucket)` — Khớp 100%.
- **OrderBy:** `ORDER BY (severity_bucket, service_name, event_date, created_at, id)` — Khớp 100%.
- **TTL (3 quy tắc bắt buộc):**
  - `toDateTime(created_at) + INTERVAL 14 DAY DELETE WHERE severity_bucket = 1` (`Normal`)
  - `toDateTime(created_at) + INTERVAL 60 DAY DELETE WHERE severity_bucket = 2` (`Warning`)
  - `toDateTime(created_at) + INTERVAL 180 DAY DELETE WHERE severity_bucket = 3` (`Error`)
- **Settings:** `index_granularity = 8192, ttl_only_drop_parts = 1` — Khớp 100%.
- **Secondary Indexes (6 chỉ mục bắt buộc):**
  1. `INDEX idx_log_type log_type TYPE minmax GRANULARITY 3`
  2. `INDEX idx_date event_date TYPE minmax GRANULARITY 3`
  3. `INDEX idx_trace_id trace_id TYPE bloom_filter(0.01) GRANULARITY 4` *(khuyến nghị hạ `GRANULARITY 1` cho `trace_id` để tìm 1 trace nhanh hơn)*
  4. `INDEX idx_query_code query_code TYPE bloom_filter(0.01) GRANULARITY 4`
  5. `INDEX idx_error_code error_code TYPE bloom_filter(0.01) GRANULARITY 4`
  6. `INDEX idx_source source TYPE tokenbf_v1(32768, 3, 0) GRANULARITY 4`

| # | Tên cột ClickHouse | Kiểu & Codec ClickHouse | `facare-aiot-backend` (`SystemLog` / `TrackerLogAddCommand`) | `NpOn.Net-V2` Hiện tại (`tracker.proto` / `SystemLog.cs` / `SystemLogRModel.cs`) | Thiết kế Đề xuất cho `NpOn.Net-V2` (100% Parity + Khắc phục Drift) |
|---|---|---|---|---|---|
| 1 | `id` | `UUID DEFAULT generateUUIDv4()` | `Guid Id` (`[Pk("id")]`, Proto 1), sinh UUIDv7 (`CreateAuditId()`) | `Guid Id` (`[Pk("id")]`, `SystemLog.cs:13`), sinh `IndexerMode.CreateGuid()` (UUIDv7) | **Giữ nguyên 1:1** (`UUIDv7` qua `IndexerMode.CreateAuditId()`). |
| 2 | `created_at` | `DateTime64(3) CODEC(Delta, ZSTD(1))` | `DateTime CreatedAt` (Proto 2), chuẩn hóa UTC chống lệch `-7h` | `DateTime CreatedAt` (`SystemLog.cs:14`), Proto 1 `event_date_unix_ms`; `SystemLogRModel` đã kế thừa `CreatedAt -> "created_at"` qua `BaseTrackerRModelFromGrpcTable` (`:12,24`), tách biệt với `EventDate -> "event_date"` (`Date`) | **Giữ cột `created_at` UTC**; giữ nguyên `CreatedAt -> "created_at"` từ `BaseTrackerRModelFromGrpcTable.BaseFieldMapper()` và `EventDate -> "event_date"` (`Date`) trong `SystemLogRModel.cs` (không dùng `[Field]` trên ReadModel). |
| 3 | `event_date` | `Date MATERIALIZED toDate(created_at) CODEC(DoubleDelta, ZSTD(1))` | Cột `MATERIALIZED` chỉ ở DB | Cột `MATERIALIZED` giống hệt (`init_tables_clickhouse.sql:4`) | **Giữ nguyên 1:1**. |
| 4 | `level` | `UInt8 CODEC(ZSTD(1))` | `byte Level` (Proto 3): `2`=Info, `3`=Warn, `4`=Error, `5`=Critical | `ETrackerLogLevel` (`[Flags] byte`): `1`=Info, `2`=Warn, `4`=Error, `8`=Crit, `16`=Debug | **Cảnh báo lệch mã số:** Đồng bộ bảng ánh xạ `ToClickHouseLevel()` hoặc chuẩn hóa enum thống nhất với dashboard Grafana (`WHERE level >= 3`). |
| 5 | `log_type` | `Int16 CODEC(ZSTD(1))` | `ETrackerLogType` (Proto 4): `0`=Unknown, `1`=HttpGateway, `2`=GrpcService, `3`=DatabaseQuery, `4`=Audit, `5`=System | `TrackerLogTypes.CombineFlags()` (`1`=ErrorLog, `2`=EventLog, `4`=AuditLog, `8`=TraceLog) | **Cần đồng bộ ngữ nghĩa:** Bổ sung `HttpGateway`, `GrpcService`, `DatabaseQuery`, `RabbitMq`, `System` hoặc ánh xạ tường minh để Grafana filter `channel` (`log_type`) hoạt động 1:1. |
| 6 | `source` | `String DEFAULT '' CODEC(ZSTD(1))` | `options.ServiceName`, `categoryName` (ILogger), Producer/Consumer class | `string Source` (`TrackerLogAddCommand` Proto 3), gán tên middleware/interceptor | **Giữ nguyên 1:1**. |
| 7 | `message` | `String DEFAULT '' CODEC(ZSTD(3))` | Tóm tắt đã mask (tối đa `2048` ký tự với ILogger/Channel) | `string Message` (Proto 4), cắt ngắn `MaxMessageLength = 2048` | **Giữ nguyên 1:1**. |
| 8 | `process_uid` | `Nullable(UUID)` | `Guid? ProcessUid` (Proto 7) | `Guid? ProcessUId` (`SystemLog.cs:21`), Proto 24 `process_uid`; `SystemLogRModel` đã kế thừa `Guid? ProcessUId -> "process_uid"` qua `BaseTrackerRModelFromGrpcTable` (`:14,26`), nhưng `SystemLogRModel.cs:34` khai báo dư `string? ProcessUid` (`[ProtoMember(25)]`) không map | **Giữ nguyên cột**; xóa thuộc tính `string? ProcessUid` dư thừa tại `SystemLogRModel.cs:34` và tiếp tục dùng `Guid? ProcessUId` kế thừa từ `BaseTrackerRModelFromGrpcTable`. |
| 9 | `trace_id` | `String DEFAULT '' CODEC(ZSTD(1))` | W3C 32-hex `TraceId` (`TraceContext.CurrentTraceId`, Proto 8) | `string? TraceId` (`SystemLog.cs:22`, Proto 7) | **Giữ nguyên 1:1**; thống nhất cấp qua `TraceContext` dùng `Activity.Current?.TraceId`. |
| 10 | `correlation_id` | `String DEFAULT '' CODEC(ZSTD(1))` | `HC-yyyyMMdd-HHmmss-XXXXXX` (UTC+7) hoặc `X-Correlation-Id`/`x-saga-id` (Proto 9) | `string? CorrelationId` (`SystemLog.cs:23`, Proto 8), hiện fallback về `traceId` | **Nâng cấp chuẩn `facare`:** Sinh mã đọc được cho người dùng/CSKH (`NP-yyyyMMdd-HHmmss-XXXXXX` hoặc `HC-...` tùy cấu hình prefix) khi client không gửi `X-Correlation-Id`. |
| 11 | `service_name` | `LowCardinality(String) DEFAULT '' CODEC(ZSTD(1))` | `TrackerPipelineOptions.ServiceName` (`TrackerServiceName`, Proto 10) | `string? ServiceName` (`SystemLog.cs:24`, Proto 9) | **Giữ nguyên 1:1**; đồng bộ env `TrackerServiceName` cho mọi container. |
| 12 | `action_name` | `LowCardinality(String) DEFAULT '' CODEC(ZSTD(1))` | `"{Method} {Path}"`, `IService.Method`, `RMQ PUBLISH/CONSUME`, `"Service.Started"` (Proto 11) | `string? ActionName` (`SystemLog.cs:25`, Proto 10) | **Giữ nguyên 1:1**; bổ sung event `"Service.Started"` khi `TrackerLogBackgroundFlusher` khởi động. |
| 13 | `category` | `Int32 DEFAULT 0 CODEC(T64, ZSTD(1))` | `ETrackerLogCategory` (`0`=Unknown, `1`=Request, `2`=Security, `3`=Performance, `4`=Business, `5`=Infrastructure) | `ETrackerPipelineCategory` (`1`=GatewayHttpRequest .. `8`=BackgroundJob) | **Cảnh báo lệch mã số:** Panel 14 Grafana của `facare` lọc `category = 3` (`Performance`), trong khi `3` ở `NpOn` lại là `GrpcOutbound`! Cần thống nhất enum hoặc giữ giá trị `3 = Performance` / thêm bảng map rõ trong tài liệu thiết kế. |
| 14 | `severity_bucket` | `Int32 DEFAULT 1 CODEC(T64, ZSTD(1))` | `1`=Normal, `2`=Warning, `3`=Error (Proto 13) | `ETrackerSeverityBucket` (`1`=Normal, `2`=Warning, `3`=Error, Proto 12) | **Khớp 100%**. |
| 15 | `is_success` | `Bool DEFAULT false` | `true` nếu không exception, `!HasSystemError`, HTTP `<400` / gRPC `OK` (Proto 14) | `bool IsSuccess` (Proto 13) | **Giữ nguyên 1:1**; bổ sung kiểm tra `TraceContext.HasSystemError`. |
| 16 | `has_warning` | `Bool DEFAULT false` | `true` nếu Warning bucket (Proto 15) | `bool HasWarning` (Proto 14) | **Khớp 100%**. |
| 17 | `status_code` | `Int32 DEFAULT 0 CODEC(T64, ZSTD(1))` | HTTP (`101`, `200..500`), gRPC (`0..16`), RMQ (`200`/`500`) (Proto 16) | `int StatusCode` (Proto 15) | **Giữ nguyên 1:1**; khôi phục xử lý WebSocket `101` (`Normal`, không coi là slow warning). |
| 18 | `duration_ms` | `Float64 DEFAULT 0 CODEC(Gorilla, ZSTD(1))` | `Stopwatch.GetElapsedTime` (ms) (Proto 17) | `double DurationMs` (Proto 16) | **Khớp 100%**. |
| 19 | `query_code` | `LowCardinality(String) DEFAULT '' CODEC(ZSTD(1))` | Mã truy vấn `GeneralService` (Proto 18) | `string? QueryCode` (Proto 17) | **Khớp 100%**; khuyến nghị điền `QueryCode` tại UDAL/General client interceptor khi thực thi câu lệnh `tblmaster`. |
| 20 | `error_code` | `LowCardinality(String) DEFAULT '' CODEC(ZSTD(1))` | Tên Exception, `LastSystemErrorCode`, `EventId.Id` (Proto 19) | `string? ErrorCode` (Proto 18) | **Giữ nguyên 1:1**. |
| 21 | `error_message` | `String DEFAULT '' CODEC(ZSTD(3))` | Masked detail (`1024` HTTP/gRPC; `2048` ILogger/Channel, Proto 20) | `string? ErrorMessage` (Proto 19, `MaxErrorMessageLength = 4096`) | **Giữ nguyên 1:1** (cắt gọn an toàn & luôn qua `SensitiveDataMasker`). |
| 22 | `input_payload` | `String DEFAULT '' CODEC(ZSTD(3))` | Query string + Body (6d0ecd31: 32KB/3072 chars), gRPC JSON lỗi, RMQ message lỗi (Proto 21) | `string? InputPayload` (Proto 20, `MaxInputPayloadLength = 4096`) | **Giữ nguyên 1:1**; giữ logic đọc body an toàn có giới hạn kích thước từ `6d0ecd31` (không để mất như `4965738e`). |
| 23 | `output_summary` | `String DEFAULT '' CODEC(ZSTD(3))` | `"HTTP <status> [(err)]"`, `"gRPC <status>"`, `"RMQ Published/Ack/Error"` (Proto 22) | `string? OutputSummary` (Proto 21, `MaxOutputSummaryLength = 2048`) | **Giữ nguyên 1:1**. |
| 24 | `client_ip` | `String DEFAULT '' CODEC(ZSTD(1))` | `X-Forwarded-For` / `RemoteIpAddress` / `context.Peer` (Proto 23) | `string? ClientIp` (Proto 22, ưu tiên `RawRemoteIpContextItemKey`) | **Giữ nguyên 1:1** (ưu tiên giữ bảo vệ chống XFF Spoofing của `CommonProgram.cs:221-232`). |
| 25 | `account_id` | `String DEFAULT '' CODEC(ZSTD(1))` | `"UserName (AccountId)"` / claim / `x-account-id` (Proto 24) | `string? AccountId` (Proto 23, đọc `sid`/`NameIdentifier`/`sub`) | **Giữ nguyên 1:1**; lan truyền thêm `x-account-id` qua gRPC & Broker headers. |
| *(Mở rộng)* | `span_id`, `parent_span_id` | `String DEFAULT '' CODEC(ZSTD(1))` | Chưa có (chỉ có `TraceContext.CurrentSpanId` trong RAM) | Chưa có | **Khuyến nghị bổ sung tùy chọn (Additive-only):** Cho phép Grafana/OTel dựng cây Trace Waterfall cha–con mà không phá vỡ 25 cột gốc (24 cột ghi + 1 cột `MATERIALIZED event_date`). |

---

### 3.2 Bảng Đối Chiếu 1:1 Toàn Bộ 8 Cột Materialized View `mv_system_log_1m_stats`

- **Engine:** `SummingMergeTree()` | **PartitionBy:** `(toYYYYMM(bucket_minute), severity_bucket)` | **OrderBy:** `(severity_bucket, service_name, category, bucket_minute)` | **TTL:** `bucket_minute + INTERVAL 180 DAY DELETE` | **Settings:** `index_granularity = 8192`.

| # | Tên cột ClickHouse | Kiểu & Biểu thức ClickHouse | `facare-aiot-backend` | `NpOn.Net-V2` Hiện tại | Thiết kế Đề xuất `NpOn.Net-V2` |
|---|---|---|---|---|---|
| 1 | `bucket_minute` | `DateTime`, `toStartOfMinute(created_at)` | `bucket_minute` (`SystemLogMinuteStatsRModel`) | `bucket_minute` (`init_tables_clickhouse.sql:49`), **Lỗi Grafana JSON** gọi `minute_bucket` (`npon-tracker-logs-dashboard.json:433`) | Giữ `bucket_minute`; **sửa SQL Panel 12 Grafana** từ `minute_bucket` → `bucket_minute`. |
| 2 | `severity_bucket` | `Int32` | `severity_bucket` | `severity_bucket` | **Khớp 100%**. |
| 3 | `service_name` | `LowCardinality(String)` | `service_name` | `service_name` | **Khớp 100%**. |
| 4 | `category` | `Int32` | `category` | `category` | **Khớp 100%**. |
| 5 | `total_count` | `UInt64`, `count()` | `total_count` | `total_count` (`init_tables_clickhouse.sql:53`), **Lỗi Grafana JSON** gọi `log_count` (`npon-tracker-logs-dashboard.json:433`) | Giữ `total_count`; **sửa SQL Panel 12 Grafana** từ `sum(log_count)` → `sum(total_count)`. |
| 6 | `error_count` | `UInt64`, `countIf(severity_bucket = 3)` | `error_count` | `error_count` | **Khớp 100%**. |
| 7 | `warning_count` | `UInt64`, `countIf(severity_bucket = 2)` | `warning_count` | `warning_count` | **Khớp 100%**. |
| 8 | `total_duration_ms` | `Float64`, `sum(duration_ms)` | `total_duration_ms` | `total_duration_ms` | **Khớp 100%**. |

---

### 3.3 Bảng Đối Chiếu 1:1 Toàn Bộ Prometheus Metrics, Scrape Jobs & Alert Rules

#### A. Per-Service Client Metrics (10 chỉ số trên `/metrics` của mọi Gateway & Microservice)

| # | Metric `facare-aiot-backend` | Nhãn (Labels) & Kiểu | `NpOn.Net-V2` Hiện tại | Metric Đề xuất cho `NpOn.Net-V2` |
|---|---|---|---|---|
| 1 | `hcare_service_up` | Gauge (`{service}`) | *Chưa có `TrackerClientMetrics`* | `npon_service_up{service}` |
| 2 | `hcare_service_tracker_enabled` | Gauge (`{service}`, `0\|1`) | *Chưa có* | `npon_service_tracker_enabled{service}` |
| 3 | `hcare_service_requests_total` | Counter (`{service, protocol, severity_bucket}`) | *Chưa có* | `npon_service_requests_total{service, protocol, severity_bucket}` (`http`/`grpc`) |
| 4 | `hcare_service_request_duration_ms_sum` | Counter (`{service, protocol}`) | *Chưa có* | `npon_service_request_duration_ms_sum{service, protocol}` |
| 5 | `hcare_service_request_duration_ms_count` | Counter (`{service, protocol}`) | *Chưa có* | `npon_service_request_duration_ms_count{service, protocol}` |
| 6 | `hcare_service_app_logs_total` | Counter (`{service, severity_bucket}` — `warning`/`error`) | *Chưa có* | `npon_service_app_logs_total{service, severity_bucket}` |
| 7 | `hcare_service_tracker_enqueued_total` | Counter (`{service}`) | *Chưa có* | `npon_service_tracker_enqueued_total{service}` |
| 8 | `hcare_service_tracker_dropped_total` | Counter (`{service}`) | *Chưa có* | `npon_service_tracker_dropped_total{service}` |
| 9 | `hcare_service_tracker_flushed_total` | Counter (`{service}`) | *Chưa có* | `npon_service_tracker_flushed_total{service}` |
| 10 | `hcare_service_tracker_flush_errors_total` | Counter (`{service}`) | *Chưa có* | `npon_service_tracker_flush_errors_total{service}` |
| *(Bổ sung)* | *(Không có ở `facare`)* | Histogram + Counter | *Chưa có* | `npon_service_request_duration_ms_bucket{service, protocol, le}` (tính P95/P99 + **Exemplar** `trace_id`) và `npon_service_tracker_fallback_total{service, sink}` |

#### B. TrackerService Metrics (9 chỉ số + `/metrics/json` trên port `40013` HTTP/1.1)

| # | Metric `facare-aiot-backend` (`TrackerLogMetrics.cs`) | Nhãn (Labels) & Kiểu | `NpOn.Net-V2` Hiện tại (`TrackerLogMetrics.cs`) | Đề xuất đồng bộ cho `NpOn.Net-V2` |
|---|---|---|---|---|
| 1 | `hcare_tracker_clickhouse_enabled` | Gauge (`0\|1`) | **Thiếu** | Bổ sung `npon_tracker_clickhouse_enabled` (nhận diện lỗi `IsUseClickhouse=false` hoặc mất kết nối). |
| 2 | `hcare_tracker_push_logs_requests_total` | Counter | `npon_tracker_push_logs_requests_total` | **Khớp 100%**. |
| 3 | `hcare_tracker_push_logs_empty_total` | Counter | `npon_tracker_push_logs_empty_total` | **Khớp 100%**. |
| 4 | `hcare_tracker_logs_ingested_total` | Counter (`{severity_bucket, category}`) | `npon_tracker_logs_ingested_total{severity_bucket, category}` | **Khớp 100%**. |
| 5 | `hcare_tracker_logs_persisted_total` | Counter (`{severity_bucket}`) | `npon_tracker_logs_persisted_total{severity_bucket}` | **Khớp 100%**. |
| 6 | `hcare_tracker_logs_dropped_total` | Counter (`{severity_bucket}`) | `npon_tracker_logs_dropped_total{severity_bucket}` | **Khớp 100%**. |
| 7 | `hcare_tracker_queue_depth` | Gauge (`{severity_bucket}`) | `npon_tracker_queue_depth{severity_bucket}` | **Khớp 100%**. |
| 8 | `hcare_tracker_batch_flush_duration_ms` | Gauge (`{severity_bucket}`) | `npon_tracker_batch_flush_duration_ms{severity_bucket}` | **Khớp 100%**. |
| 9 | `hcare_tracker_batch_flush_count_total` | Counter (`{severity_bucket}`) | `npon_tracker_batch_flush_count_total{severity_bucket}` | **Khớp 100%**. |
| 10 | `GET /metrics/json` | `{ service, clickHouseEnabled, enqueued, written, dropped }` | **Thiếu** | Bổ sung endpoint `/metrics/json` (AllowAnonymous trên port `40013` HTTP/1.1) phục vụ kiểm tra nhanh sức khỏe. |

#### C. Prometheus Scrape Jobs (6 nhóm) & Alert Rules (5 quy tắc)

- **Scrape Jobs:** `prometheus` (`localhost:9090`), `npon-tracker-service` (**bắt buộc sửa port từ `40003` → `40013`** và bỏ `127.0.0.1` trong `tracker-service.yaml`), `npon-gateways` (`sso` + các BFF, `honor_labels: true`), `npon-microservices` (`accountservice`, `generalservice`, `migrationservice`, `honor_labels: true`), `npon-clickhouse` (`:9363/metrics`), `npon-rabbitmq` (`:15692/metrics`) / `redpanda` (`:9644`).
- **Alert Rules (5 quy tắc chuẩn `facare` cần giữ đủ trong `monitoring-stack.yaml`):**
  1. `HighTrackerErrorRate`: `sum(rate(npon_tracker_logs_ingested_total{severity_bucket="error"}[5m])) > 10` for `2m` (`warning`).
  2. `TrackerErrorLogsDropped`: `increase(npon_tracker_logs_dropped_total{severity_bucket="error"}[5m]) > 0` for `0m` (`critical`) *(lưu ý: `NpOn` hiện dùng gauge raw `> 0`, đổi sang `increase(...[5m]) > 0` chuẩn `facare` để tự reset sau khi hết sự cố)*.
  3. `TrackerErrorQueueBacklog`: `npon_tracker_queue_depth{severity_bucket="error"} > 5000` for `1m` (`warning`).
  4. `TrackerClickHouseDisabled` *(thiếu ở `NpOn`)*: `npon_tracker_clickhouse_enabled == 0` for `2m` (`warning`).
  5. `NpOnServiceDown` *(thiếu ở `NpOn`)*: `up{job=~"npon-gateways|npon-microservices|npon-tracker-service"} == 0` for `1m` (`critical`).

---

### 3.4 Bảng Đối Chiếu Grafana Datasources, Template Variables & Dashboards

- **Datasources (`datasources.yaml`):** `Prometheus` (`uid: prometheus`, default), `Loki` (`uid: loki`), `ClickHouse` (`uid: clickhouse`, `grafana-clickhouse-datasource`, protocol `native`, port `9000`, DB `np_on_db`). — **Đã khớp cấu trúc 1:1.**
- **Dashboard 1 — Trace, Log Explorer & Pipeline (`npon-tracker-logs-dashboard.json` bổ sung đầy đủ từ `hcare-tracker-logs-dashboard.json`):**
  - **5 Template Variables chuẩn `facare`:** `trace_id` (textbox), `search` (textbox), `account_id` (textbox), `service_name` (query `SELECT DISTINCT service_name FROM np_on_db.system_log WHERE service_name != '' ORDER BY service_name`, multi, `allValue: "__ALL__"`), `severity_bucket` / `severity_level` (`ERROR : 3, WARN : 2, INFO : 1`, multi, `allValue: "__ALL__"`). *(Hiện `NpOn` mới chỉ có 1 biến `severity_bucket`.)*
  - **Đầy đủ các Panel tương đương 1:1:**
    - *Trace Timeline & Log Explorer* (`facare id=2`, Table truy vấn `system_log` có Data Links trên `request_id`/`trace_id` khoan thẳng sang `var-trace_id` và sang Dashboard Loki `var-search`, lọc 6 cột `action_name`, `message`, `error_message`, `error_code`, `input_payload`, `query_code`) — **Cần bổ sung vào `NpOn`**.
    - *Lỗi & Cảnh báo gần đây* (`facare id=3`, `severity_bucket IN (2, 3) ... LIMIT 100`) — **Đã có (`id=13` trong `NpOn`)**.
    - *Tổng quan Service* (`facare id=11`, `count()`, `countIf(severity_bucket=3)`, `countIf(severity_bucket=2)`, `error_rate_pct`, `avg(duration_ms)`, `quantile(0.95)(duration_ms)`) — **Cần bổ sung**.
    - *Top 20 Action chậm nhất* (`facare id=12`, `WHERE duration_ms > 0 AND status_code != 101 GROUP BY service, channel, action ORDER BY p95_ms DESC LIMIT 20`) — **Cần bổ sung**.
    - *Request chậm >= 2s (Performance)* (`facare id=14`, `WHERE status_code != 101 AND is_success = 1 AND (category = 3 OR duration_ms >= 2000)`, khôi phục logic từ `6d0ecd31` bị `4965738e` xóa) — **Cần bổ sung**.
    - *Lưu lượng Log/Warning/Error theo phút* (`facare id=13`, `mv_system_log_1m_stats`) — **Đã có (`id=12` trong `NpOn`, cần sửa `minute_bucket` → `bucket_minute` và `log_count` → `total_count`)**.
    - *HTTP/gRPC Throughput & Error Rate theo service* (`facare id=22` Per-Service Request Rate & `facare id=23` Per-Service Warning & Error Rate; `npon_service_requests_total`, `npon_service_app_logs_total`) — **Cần bổ sung cùng `TrackerClientMetrics`**.
    - *Tracker Pipeline Health* (`facare id=102..107`: `id=102` Ingestion Rate, `id=103` Error Queue Depth, `id=104` Error Logs Dropped, `id=105` Persisted Rate, `id=106` Batch Flush Duration & Throughput, `id=107` Physical Partitions & ZSTD Compression `system.parts`) — **Đã có (`id=2,3,4,5,7,8,9,10,14` trong `NpOn`)**.
- **Dashboard 2 — Pod & Infrastructure Logs (Loki):**
  - *Bổ sung dashboard riêng cho Loki* (`npon-pod-logs-dashboard.json`) tương đương `hcare-pod-logs-dashboard.json` với 2 biến `container` (`label_values({namespace="npon-v2"}, container)`), `search` (textbox) và 2 panel: Timeseries `count_over_time` theo container + Logs stream nhận drill-down `var-search` từ `trace_id`/`correlation_id` bên ClickHouse.

---

### 3.5 Bảng Đối Chiếu 1:1 Ngữ Cảnh Tương Quan (`TraceId`), Headers, Che Giấu Bí Mật & Cắt Ngắn Payload

| Thành phần | Chuẩn `facare-aiot-backend` | Hiện trạng `NpOn.Net-V2` | Đề xuất cho `NpOn.Net-V2` (100% Parity + Vá lỗ hổng) |
|---|---|---|---|
| **`TraceId`** | W3C 32-hex (`Activity.Current?.TraceId` / `traceparent`) | `Activity.Current?.TraceId` -> `X-Trace-Id` -> `TraceIdentifier` -> `CreateHexGuidString()` | **Chuẩn hóa 1:1 qua `TraceContext`**; ưu tiên đọc `traceparent` trước `X-Trace-Id`. |
| **`SpanId`** | `Activity.Current?.SpanId` (16-hex) | Đọc vào `ProcessUid` nếu không có `X-Process-Uid` (`TrackerGatewayLoggingMiddleware.cs`) | Tách rõ `SpanId` khỏi `ProcessUid` để giữ nguyên nghĩa nghiệp vụ cho `ProcessUid`. |
| **`CorrelationId`** | `HC-yyyyMMdd-HHmmss-XXXXXX` (UTC+7, bảng chữ cái 32 ký tự không gây nhầm `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`) | Fallback về `traceId` nếu thiếu header `X-Correlation-Id`/`X-Request-Id` | **Áp dụng generator `HC-...` / `NP-yyyyMMdd-HHmmss-XXXXXX`** (cấu hình prefix) để CSKH đọc/đọc miệng chính xác. |
| **HTTP Headers & CORS Exposed** | `traceparent`, `X-Trace-Id`, `X-Correlation-Id`, `X-Request-Id`; CORS Expose cả 3 header | Chưa ghi response headers & chưa expose CORS trong `TrackerGatewayLoggingMiddleware` | Ghi đủ `X-Trace-Id`, `X-Correlation-Id`, `X-Request-Id` vào `context.Response.Headers` và thêm vào CORS `WithExposedHeaders`. |
| **gRPC Metadata Propagation** | `traceparent`, `x-trace-id`, `x-correlation-id`, `x-account-id`, `Authorization`, `caller-*` | `SharedGrpcInterceptor` chỉ gửi `caller-npon-ss`, `authorization` | Bổ sung truyền `traceparent`, `x-trace-id`, `x-correlation-id`, `x-account-id` trong `SharedGrpcInterceptor` + đọc tại Server `TrackerGrpcLoggingInterceptor`. |
| **Broker Headers (RabbitMQ / Kafka)** | `traceparent`, `x-trace-id`, `x-correlation-id`, `x-account-id`, fallback `x-saga-id` | Chưa tiêm tự động qua `TraceContext` | Tạo `TracingRabbitMqProducer` / `TracingKafkaProducer` tại `Common/Messaging` (KHÔNG đặt trong `Controllers/`). |
| **API Error Response `TraceId`** | `CommonApiResponse.TraceId` & `MobileCommonResponseApi.TraceId` (gắn khi `MarkSystemError` / lỗi hệ thống) | **Chưa có** trên `CommonApiResponse` / `CommonApiResponse<T>` | Bổ sung `[ProtoMember(9/11)] public string? TraceId { get; set; }` cho cả `CommonApiResponse` và `CommonApiResponse<T>` (đồng bộ cả Mobile/Web). |
| **`SensitiveDataMasker` Keys** | 25 JSON keys (`password`, `oldPassword`, `newPassword`, `confirmPassword`, `passwd`, `pwd`, `secret`, `clientSecret`, `token`, `accessToken`, `access_token`, `refreshToken`, `refresh_token`, `idToken`, `firebaseToken`, `jwt`, `authorization`, `apiKey`, `api_key`, `privateKey`, `private_key`, `cookie`, `otp`, `pin`, `passcode`) + 12 query keys | 9 mẫu substring (`password`, `pwd`, `token`, `secret`, `authorization`, `cookie`, `apikey`, `jwt`, `connectionstring`) dùng `JsonNode` + form + query | **Kết hợp ưu điểm cả hai:** giữ `JsonNode` traversal của `NpOn` (che được cả giá trị số như `"otp": 123456` và chuỗi) + bổ sung đủ danh sách khóa của `facare` (`otp`, `pin`, `passcode`, `privateKey`, `firebaseToken`, `connectionstring`) + regex che `Bearer <jwt>` và JSON escaped `\"password\":\"...\"`. |
| **Giới hạn cắt ngắn (Truncation)** | `MaxPayloadChars = 4096`; `512` inline error; `1024` `ErrorMessage`/`InputPayload` (gRPC); `2048` ILogger/Channel; `3072` body (6d0ecd31); `64`/`128` header | `MaxCaptureBodyChars = 8192`; `MaxInputPayloadLength = 4096`; `MaxErrorMessageLength = 4096`; `MaxMessageLength = 2048`; `MaxOutputSummaryLength = 2048`; `MaxAttributeValueLength = 1024` | Giữ hằng số `TrackerPipelineConstants` của `NpOn` và giới hạn đọc body tối đa **32 KB** stream buffer trước khi mask & cắt về `4096` ký tự để chống phình RAM khi upload/JSON lớn. |

---

## Phần 4 (R3) — Bộ Kỹ Năng Mới & Cập Nhật Trong `.agents/skills/`

Để chuẩn hóa tri thức cho AI Agent và Developer trước khi chỉnh sửa mã nguồn production của `NpOn.Net-V2`, các kỹ năng sau đã được tổng hợp từ thực tiễn kiểm chứng trên GitHub kết hợp kiến trúc nội bộ của `NpOn.Net-V2`:

1. **Tạo mới `.agents/skills/observability-logging-correlation/SKILL.md`:** Quy chuẩn quan sát phân tán Grafana + ClickHouse + OpenTelemetry (`Activity.Current`/W3C `traceparent`, `TraceId`/`CorrelationId`, `[LoggerMessage]` zero-allocation, `SensitiveDataMasker`, đường ống 3 phân vùng bất đồng bộ + Dual-Tier Fallback WAL/DLQ, tối ưu `MergeTree`/`BloomFilter`/`TTL`/`SummingMergeTree`, Prometheus Histogram + Exemplars).
2. **Tạo mới `.agents/skills/clean-boundaries-di/SKILL.md`:** Quy chuẩn ranh giới hệ thống và Dependency Injection sạch (quy tắc phụ thuộc hướng tâm, tách `HttpCommonProgram` vs `GrpcMicroserviceProgram`, Composition Root & `*AppExtUse`, Ports & Adapters tách rời RabbitMQ/Kafka/DB khỏi logic nghiệp vụ, cấm Service Locator / Captive Dependency / Static Side-Effects / `BuildServiceProvider()`, kiểm định tự động với `NetArchTest` & `run-harness.ps1`).
3. **Tạo mới `.agents/skills/csharp-clean-code/SKILL.md`:** Quy chuẩn viết mã C#/.NET 10 sạch, dễ đọc (`dotnet/runtime` naming `_camelCase`/`s_camelCase`, Allman braces, Guard Clauses, độ sâu lồng ghép $\le 3$, Single Responsibility, Strongly-Typed Enums cấm Magic Numbers, `<Nullable>enable</Nullable>`, `CancellationToken` & `await using`, XML docs trên contract công khai, và vùng bảo vệ tuyệt đối **Dynamic IL Emit** + **Zero-Allocation**).
4. **Cập nhật nhẹ 3 skill hiện có:** `service-tracker/SKILL.md` (liên kết sang `observability-logging-correlation`), `architecture-analysis/SKILL.md` (liên kết `clean-boundaries-di` + bổ sung bảng thuật ngữ 3 cột), và `code-review-excellence/SKILL.md` (liên kết 3 skill mới + bổ sung bảng thuật ngữ 3 cột).

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **3-Pillar Observability** | Quan sát hệ thống 3 trụ cột | Kết hợp đồng bộ Logs (ClickHouse/Loki), Metrics (Prometheus) và Traces (`TraceId`/`traceparent`) để chẩn đoán sự cố phân tán. |
| **Architecture Fitness Function** | Hàm kiểm định thể lực kiến trúc | Bộ unit test tự động (như `NetArchTest` hoặc `ArchitectureComplianceTests`) đánh rớt build nếu phát hiện phụ thuộc trái ranh giới. |
| **Backpressure** | Điều tiết áp lực ngược | Cơ chế bảo vệ hệ thống khi hạ nguồn chậm bằng hàng đợi giới hạn dung lượng (`BoundedChannel`) và xả tải có chọn lọc. |
| **Bounded Channel** | Kênh đệm giới hạn dung lượng | Hàng đợi bất đồng bộ lock-free giới hạn phần tử trong RAM (`Channel.CreateBounded`) ngăn lỗi tràn bộ nhớ (OOM). |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI nghiêm trọng khi một service `Singleton` giữ tham chiếu tới một service `Scoped` hoặc `IDisposable` `Transient`. |
| **Centralized Telemetry Service** | Dịch vụ thu thập telemetry tập trung | Mô hình gom luồng ghi log/metric qua một service chuyên biệt (`NpOn.TrackerService`) để tối ưu batch OLAP và cách ly DB driver. |
| **Circuit Breaker** | Bộ ngắt mạch tự động | Cơ chế tạm ngưng gọi `TrackerService` trong một khoảng thời gian (vd: `30s`) khi đầu thu lỗi liên tiếp, chuyển hướng sang Fallback Sink. |
| **Composition Root** | Gốc lắp ghép phụ thuộc | Điểm duy nhất tại tầng ngoài cùng (`Program.cs`) nơi toàn bộ DI container được cấu hình và lắp ghép. |
| **Correlation ID** | Mã tương quan nghiệp vụ | Định danh dễ đọc (`HC-yyyyMMdd-HHmmss-XXXXXX`) gắn xuyên suốt các request, queue và phản hồi lỗi để hỗ trợ tra cứu nhanh. |
| **Dead Letter Queue (DLQ)** | Hàng đợi thư chết | Kênh lưu trữ riêng biệt các bản ghi hoặc message không thể ghi/xử lý thành công để tránh mất dữ liệu và cho phép phát lại. |
| **Distributed Tracing** | Truy vết phân tán | Kỹ thuật theo dõi trọn vẹn hành trình một yêu cầu đi qua Gateway, nhiều Microservice gRPC và Broker qua W3C `traceparent`. |
| **Dual-Tier Resilience** | Khả năng chịu lỗi hai tầng | Kết hợp hàng đợi RAM gRPC làm đường chính và WAL đĩa cục bộ (NDJSON) / DLQ làm đường dự phòng khi collector gián đoạn. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Kỹ thuật dùng `DynamicMethod` (`BulkDomainRowExtractor`, `DynamicObjectMapper`) đạt tốc độ ánh xạ native mà không dùng Reflection. |
| **Fail-Open Pipeline** | Đường ống mở khi gặp lỗi | Thiết kế đảm bảo lỗi từ hệ thống ghi log không bao giờ làm sập hoặc chậm luồng nghiệp vụ chính của người dùng. |
| **Global Mutable State** | Trạng thái toàn cục có thể thay đổi | Phản mẫu như biến static `_channelLogSink` bị ghi đè trong constructor DI, gây xung đột giữa các host hoặc test song song. |
| **Inward Dependency Rule** | Quy tắc phụ thuộc hướng tâm | Nguyên tắc Clean Architecture: tầng Core/Common chỉ định nghĩa Port trừu tượng, không phụ thuộc ngược vào Microservices hay Gateway. |
| **OLAP (Online Analytical Processing)** | Xử lý phân tích dữ liệu lớn trực tuyến | Kho lưu trữ dạng cột ClickHouse tối ưu nén `ZSTD` và truy vấn thống kê log tốc độ cao trên Grafana. |
| **Ports and Adapters** | Kiến trúc Cổng và Bộ chuyển đổi | Tách biệt giao diện nghiệp vụ (`ITelemetryLogPublisher`) khỏi công nghệ truyền tải cụ thể (gRPC, Kafka, RabbitMQ, File WAL). |
| **Prometheus Exemplars** | Mẫu dẫn chứng trên chỉ số Prometheus | Cơ chế đính kèm `trace_id` vào các bucket histogram P95/P99 để chuyển 1-click từ biểu đồ độ trễ sang chi tiết trace. |
| **Regression** | Lỗi hồi quy | Sự cố chức năng đã hoạt động tốt bị xóa hoặc phá vỡ trở lại bởi commit mới (ví dụ `4965738e` ghi đè `6d0ecd31`). |
| **Service Locator Anti-Pattern** | Phản mẫu Bộ định vị dịch vụ | Việc tiêm `IServiceProvider` vào lớp nghiệp vụ để tự gọi `GetService<T>()`, che giấu phụ thuộc thật của lớp. |
| **Tail Latency** | Độ trễ phần đuôi (P95 / P99) | Độ trễ của 5% hoặc 1% yêu cầu chậm nhất, phản ánh trải nghiệm thực tế tốt hơn chỉ số trung bình (`mean`). |
| **Write-Ahead Log (WAL)** | Nhật ký ghi trước trên đĩa cục bộ | Tệp NDJSON xoay vòng tạm lưu log telemetry khi `TrackerService` hoặc ClickHouse mất kết nối để phục hồi dữ liệu sau sự cố. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Kỹ thuật viết code hot-path tái sử dụng bộ đệm (`ObjectPoolStore`, `ArrayPool<T>`, `[LoggerMessage]`) giữ `GC Gen2 = 0`. |
