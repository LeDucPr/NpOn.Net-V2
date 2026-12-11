---
name: observability-logging-correlation
description: "Quy chuẩn quan sát phân tán Grafana + ClickHouse + OpenTelemetry cho NpOn.Net-V2: lan truyền W3C traceparent (TraceId/SpanId) và CorrelationId qua HTTP/gRPC/Broker, structured logging zero-allocation ([LoggerMessage]), che giấu bí mật SensitiveDataMasker, tối ưu ClickHouse MergeTree/BloomFilter/TTL, Prometheus Histogram Exemplars và đường ống đệm bất đồng bộ có cơ chế dự phòng chống mất log."
---

# Kỹ Năng Quan Sát Phân Tán & Tương Quan Log (`Observability, Logging & Correlation Skill`)

Kỹ năng này quy định chuẩn mực thu thập log, metric và dấu vết phân tán (**Distributed Tracing** — *Truy vết phân tán*) xuyên suốt các tầng `Controllers/NpOn.SSO`, `Common/`, các `MicroServices/*` và `NpOn.TrackerService` trong **NpOn.Net-V2**.

> **Nguồn tham chiếu chuẩn thực hành từ GitHub:**
> - `https://github.com/open-telemetry/opentelemetry-dotnet` (W3C `traceparent` / `Activity.Current`, tự động gắn `TraceId` & `SpanId` vào `LogRecord`)
> - `https://github.com/grafana/clickhouse-datasource` (Data Source Links & Derived Fields khoan trực tiếp `trace_id` giữa ClickHouse, Prometheus và Loki)
> - `https://github.com/open-telemetry/opentelemetry-collector-contrib` (`clickhouseexporter` — `MergeTree`, `LowCardinality`, `CODEC(Delta, ZSTD(3))`, `BloomFilter`, `TTL`)
> - `https://github.com/dotnet/runtime` (`System.Threading.Channels` `BoundedChannelOptions` & `[LoggerMessage]` source-generated zero-allocation logging)

---

## 1. Lan Truyền Ngữ Cảnh Truy Vết Phân Tán (`W3C traceparent` & `TraceContext`)

- **Chuẩn `Activity.Current` + `AsyncLocal` (`TraceContext`):**
  - Mỗi HTTP request đi qua `TrackerGatewayLoggingMiddleware` hoặc gRPC request vào `TrackerGrpcLoggingInterceptor` phải khởi tạo/khôi phục phạm vi `Activity` theo thứ tự ưu tiên: header `traceparent` (`00-<32hex>-<16hex>-01`) → `X-Trace-Id` → `HttpContext.TraceIdentifier` → `IndexerMode.CreateHexGuidString()`.
  - Không dùng `System.Diagnostics.Activity` lồng nhau dư thừa khi `GrpcClientInstrumentation` và `HttpClientInstrumentation` cùng bật; gRPC metadata chỉ nên chuyển tiếp một bộ chuẩn hóa: `traceparent`, `x-trace-id`, `x-correlation-id`, `x-account-id` (bổ sung vào `SharedGrpcInterceptor` và `TrackerGrpcLoggingInterceptor`).
- **Tách biệt `CorrelationId` và `ProcessUid`:**
  - `CorrelationId` dùng cho tra cứu hỗ trợ vận hành/CSKH theo định dạng dễ đọc (`HC-yyyyMMdd-HHmmss-XXXXXX` hoặc `NP-...` cấu hình theo prefix, dùng bảng chữ cái không gây nhầm lẫn); chỉ fallback về `TraceId` khi header không có sẵn và trả ngược về `X-Trace-Id`, `X-Correlation-Id`, `X-Request-Id` trên HTTP Response (kèm CORS `WithExposedHeaders`) và `CommonApiResponse.TraceId` khi phát sinh lỗi hệ thống.
  - `ProcessUid` (`Guid?`) giữ nguyên cho mã quy trình/Saga nghiệp vụ; **không** gán nhầm `Activity.Current?.SpanId` vào `ProcessUid`.
- **100% Đồng bộ bộ trường tương quan (`TrackerLogAddCommand` & `system_log`):**
  - Mọi bản ghi gửi tới `NpOn.TrackerService` (`Protos/tracker/tracker.proto`) phải điền đầy đủ: `trace_id`, `correlation_id`, `service_name` (`TrackerServiceName`), `action_name`, `category`, `severity_bucket`, `status_code`, `duration_ms`, `account_id`, `client_ip`, `error_code`, `query_code`, `process_uid` (và khuyến nghị bổ sung `span_id`, `parent_span_id` dạng additive khi mở rộng thác nước trace).

---

## 2. Structured Logging Zero-Allocation & Che Giấu Bí Mật (`SensitiveDataMasker`)

- **Cấm String Interpolation trên Hot-Path:**
  - Sử dụng `[LoggerMessage(EventId = ..., Level = LogLevel.Warning, Message = "... {TraceId}")] static partial void Log...(ILogger logger, string traceId);` để tránh boxing và cấp phát chuỗi khi log level bị tắt.
  - Tuyệt đối không chèn `$"..."` trực tiếp vào `_logger.LogInformation(...)` trong middleware, gRPC interceptor hay vòng lặp UDAL (`Gen2 = 0` invariant).
- **Quy chuẩn Che Giấu Bí Mật Bắt Buộc (`SensitiveDataMasker`):**
  - Mọi payload đầu vào/đầu ra, query string, form, header hoặc thông báo ngoại lệ trước khi gán vào `InputPayload`, `ErrorMessage`, `Message` phải đi qua `SensitiveDataMasker` với giá trị che là `"***"` (`TrackerPipelineConstants.MaskedValue`).
  - Danh sách khóa nhạy cảm bắt buộc bao phủ đầy đủ chuẩn `facare` + `NpOn`: `password`, `oldPassword`, `newPassword`, `confirmPassword`, `passwd`, `pwd`, `secret`, `clientSecret`, `token`, `accessToken`, `access_token`, `refreshToken`, `refresh_token`, `idToken`, `firebaseToken`, `jwt`, `authorization`, `apiKey`, `api_key`, `privateKey`, `private_key`, `cookie`, `otp`, `pin`, `passcode`, `connectionstring`.
  - Phải xử lý được cả JSON dạng số (`"otp": 123456`), chuỗi JSON đã escape (`\"password\":\"...\"`), và chuỗi `Bearer <jwt>` lọt trong exception message; giới hạn đọc request body tối đa **32 KB** stream buffer và cắt gọn về `MaxInputPayloadLength` (`4096`).

---

## 3. Đường Ống Vận Chuyển Bất Đồng Bộ & Chịu Lỗi Hai Tầng (`Dual-Tier Resilience`)

- **Hot-Path Non-Blocking (`TrackerLogChannelPublisher`):**
  - Luồng request chỉ gọi `ITelemetryLogPublisher.TryPublish(...)` (`ChannelWriter.TryWrite`) vào 3 `BoundedChannel` tách biệt (`Error`, `Warning`, `Normal`).
  - **Chính sách xả tải có chọn lọc:** Chỉ áp dụng `DropOldest` cho kênh `Normal` khi bùng nổ lưu lượng; tuyệt đối bảo vệ kênh `Error` và `Warning` không bị lưu lượng `Normal` làm đói tài nguyên.
  - Không ghi `TraceContext.RegisterChannelLogSink(...)` qua delegate tĩnh toàn cục; mọi publisher/subscriber (gRPC, RabbitMQ, Kafka) phải nhận `ITelemetryLogPublisher` qua DI.
- **Dự phòng khi `NpOn.TrackerService` / ClickHouse gián đoạn:**
  - **Không** chỉ `catch` rồi vứt sạch batch ra log text rời (gây mất dấu hoàn toàn trên ClickHouse/Grafana).
  - Kết hợp `TrackerLogBackgroundFlusher` (gRPC `PushLogsAsync` + **Circuit Breaker** *Bộ ngắt mạch* + `DrainRemainingAsync` khi tắt Pod) với một `ITelemetryFallbackSink` gắn tại **Composition Root** (*Gốc lắp ghép*):
    1. Ghi ra **Local Rolling NDJSON WAL** (*Nhật ký ghi trước cục bộ*) mang đủ 26 trường JSON (Promtail đẩy ngay lên Loki để tra cứu tức thời theo `trace_id`, đồng thời worker replay khi `TrackerService` hồi phục); hoặc
    2. Đẩy sang Kafka/RabbitMQ DLQ tại Adapter hạ tầng nếu môi trường bật broker.
  - Luôn tăng counter metric `npon_service_tracker_dropped_total` / `npon_service_tracker_fallback_total` khi xả tải hoặc chuyển hướng dự phòng — không bao giờ nuốt lỗi âm thầm.

---

## 4. Tối Ưu ClickHouse, Prometheus Exemplars & Grafana Correlation

- **Chuẩn ClickHouse (`init_tables_clickhouse.sql` & `SystemLogRModel`):**
  - Bảng `system_log`: dùng `MergeTree` / `ReplacingMergeTree(created_at)`, `LowCardinality(String)` cho cột ít giá trị rời rạc (`service_name`, `action_name`, `query_code`, `error_code`), nén `CODEC(Delta, ZSTD(1))` cho `created_at` và `CODEC(ZSTD(3))` cho `message`/`error_message`/`input_payload`, `INDEX idx_trace_id trace_id TYPE bloom_filter(0.01) GRANULARITY 1`, phân vùng `(toYYYYMM(created_at), severity_bucket)` và `TTL ... DELETE` (`14d` Normal, `60d` Warning, `180d` Error) kèm `ttl_only_drop_parts = 1`.
  - Mọi `DateTime` trước khi gọi `ClickHouseBulkCopy` bắt buộc chuẩn hóa UTC (`DateTimeKind.Utc`) để tránh lệch `-7h` khi container đặt `TZ=Asia/Ho_Chi_Minh`.
  - Materialized View `mv_system_log_1m_stats` (`SummingMergeTree`) dùng đúng tên cột `bucket_minute` và `total_count` (kiểm tra khớp 100% giữa SQL DDL, `SystemLogMinuteStatsRModel` và query JSON trong Grafana).
- **Prometheus & Grafana Drill-Down:**
  - Tách bạch cổng Kestrel của `TrackerService`: gRPC HTTP/2 (`40003`) và Prometheus `/metrics` + `/metrics/json` HTTP/1.1 (`40013`) bind `ListenAnyIP` (tránh `127.0.0.1` chặn Prometheus pod scrape).
  - Bổ sung Histogram `npon_service_request_duration_ms_bucket` (tính P95/P99) hỗ trợ **Prometheus Exemplars** (*Mẫu dẫn chứng trên chỉ số*) gắn `trace_id`, kết hợp Grafana Data Source Links chuyển 1-click giữa Prometheus → ClickHouse `system_log` (`var-trace_id`) → Loki Pod Logs (`var-search`).
  - Bảo toàn phân loại HTTP `101` (WebSocket) là `Normal` và request chậm hợp lệ (`>= 2000ms`) vào nhóm `Performance` để tránh làm nhiễu cảnh báo `Warning`.

---

## 5. Liên Kết Skill Nội Bộ

- Chi tiết nội tại `NpOn.TrackerService` (3-partition queue, Kafka 3-topic `npon.logs.*`, đọc ClickHouse qua `GeneralService` + `ETrackerQueryCode`): xem [service-tracker](../service-tracker/SKILL.md).
- Quy tắc tách DI & Ports/Adapters cho `ITelemetryLogPublisher`: xem [clean-boundaries-di](../clean-boundaries-di/SKILL.md).
- Quy tắc ranh giới `NpOn.SSO`: xem [service-sso-gateway](../service-sso-gateway/SKILL.md).

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **BloomFilter Index** | Chỉ mục lọc xác suất Bloom | Chỉ mục phụ ClickHouse giúp khoanh vùng nhanh các block chứa `trace_id`, `error_code` hoặc `query_code`. |
| **Bounded Channel** | Kênh đệm giới hạn dung lượng | Hàng đợi bất đồng bộ giới hạn phần tử trong RAM (`Channel.CreateBounded`) ngăn OOM khi collector chậm. |
| **Circuit Breaker** | Bộ ngắt mạch tự động | Cơ chế tạm ngừng gửi RPC sang `TrackerService` trong chu kỳ hồi phục (vd: `30s`) để chuyển sang Fallback Sink. |
| **Composition Root** | Gốc lắp ghép phụ thuộc | Nơi duy nhất (`Program.cs`) gắn kết adapter gRPC/WAL/Kafka vào giao diện `ITelemetryLogPublisher`. |
| **Correlation ID** | Mã tương quan nghiệp vụ | Định danh dễ đọc (`HC-yyyyMMdd-HHmmss-XXXXXX`) giúp tra cứu đồng bộ log HTTP, gRPC, Broker và phản hồi lỗi API. |
| **Data Source Links** | Liên kết nguồn dữ liệu | Cấu hình trên Grafana cho phép bấm vào `trace_id` để nhảy trực tiếp giữa ClickHouse, Prometheus và Loki. |
| **Distributed Tracing** | Truy vết phân tán | Theo dõi hành trình xuyên suốt một yêu cầu qua Gateway, Microservices và Message Broker bằng W3C `traceparent`. |
| **Dual-Tier Resilience** | Khả năng chịu lỗi hai tầng | Kết hợp gRPC channel tốc độ cao làm đường chính và NDJSON WAL / DLQ làm đường dự phòng chống mất log `Error`. |
| **Hot-Path** | Đường thực thi nóng | Đoạn mã chạy cho mọi request (`Middleware`, `gRPC Interceptor`) bắt buộc zero-allocation và non-blocking. |
| **LowCardinality** | Kiểu dữ liệu ít giá trị rời rạc | Kiểu từ điển của ClickHouse tối ưu RAM và tốc độ lọc cho `service_name`, `action_name`, `query_code`. |
| **Prometheus Exemplars** | Mẫu dẫn chứng trên chỉ số | Nhãn `trace_id` đính kèm vào các điểm dữ liệu histogram giúp mở ngay trace của request gây spike P95/P99. |
| **Secret Masking** | Che giấu thông tin bí mật | Thay thế mật khẩu, token, OTP, JWT, chuỗi kết nối bằng `"***"` qua `SensitiveDataMasker` trước khi ghi log. |
| **Structured Logging** | Ghi nhật ký có cấu trúc | Xuất log dưới dạng cặp khóa–giá trị chuẩn hóa (`[LoggerMessage]`) thay vì chuỗi text tự do khó truy vấn. |
| **Write-Ahead Log (WAL)** | Nhật ký ghi trước trên đĩa | File NDJSON xoay vòng tạm lưu telemetry khi `TrackerService` sập để Loki đọc ngay và phát lại vào ClickHouse. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Dùng `[LoggerMessage]`, `TryWrite` và bộ đệm tái sử dụng để không tạo áp lực cho Garbage Collector. |
