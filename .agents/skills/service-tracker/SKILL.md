---
name: service-tracker
description: "Quy chuẩn kiến trúc và vận hành MicroServices/Tracker (NpOn.TrackerService): đường ống ghi log bất đồng bộ 3 phân vùng (Error/Warning/Normal) Fire-and-Forget, phân vùng ClickHouse MergeTree + Materialized Views, định tuyến Kafka 3 topic, Prometheus /metrics + Grafana alerts và BẮT BUỘC giải quyết truy vấn đọc ClickHouse qua GeneralService (ETrackerQueryCode)."
---

# Kỹ Năng Thiết Kế & Giám Sát `MicroServices/Tracker` (Tracker & Telemetry Skill)

Tài liệu này quy định kiến trúc thu thập log/telemetry tốc độ cao, cô lập lỗi 3 phân vùng, lưu trữ OLAP ClickHouse và hệ thống cảnh báo Prometheus/Grafana cho **`MicroServices/Tracker` (`NpOn.TrackerService`)**.

---

## 1. Đường Ống Ghi Log Bất Đồng Bộ 3 Phân Vùng (Fire-and-Forget 3-Partition Pipeline)

- **Nguyên tắc Hot-Path Non-Blocking**:
  - `TrackerLogService.PushLogs(...)` (cổng gRPC `40003`, hợp đồng `NpOn.Tracker.Proto`, whitelist `AllowedInterServiceIdentities`: `Sso`, `AccountService`, `TrackerService`) **CHỈ đẩy bản ghi vào `ITrackerLogIngestionQueue` (`TrackerLogPartitionedQueue`) và trả kết quả ngay lập tức**.
  - Tuyệt đối không chờ (`await`) thao tác ghi ClickHouse hay Kafka ngay trong request gRPC.
- **3 Kênh Giới Hạn Tách Biệt Vật Lý (`TrackerLogPartitionChannelOptions` & `ETrackerSeverityBucket`)**:
  - Phân loại theo `ETrackerSeverityBucket`: `Error = 3`, `Warning = 2`, `Normal = 1` (ánh xạ từ `ETrackerLogLevel` qua `ToSeverityBucket()`).
  - **Dung lượng hàng đợi & Ngưỡng Micro-batch**:
    * **`Error`** (`ErrorCap = 20000`, `ErrorBatch = 200 / 250ms`): Ưu tiên giữ lại dữ liệu tối đa, không bị lưu lượng `Normal` làm đói tài nguyên.
    * **`Warning`** (`WarningCap = 20000`, `WarningBatch = 500 / 1000ms`): Tách biệt hoàn toàn khỏi luồng `Normal`.
    * **`Normal`** (`NormalCap = 50000`, `NormalBatch = 2000 / 2500ms`): Khi bùng nổ lưu lượng vượt ngưỡng, kênh `Normal` chủ động xả tải bằng chiến lược **`DropOldest`** (*Loại bỏ bản ghi cũ nhất*), bảo vệ **0% rớt log ở kênh `Error` và `Warning`**.
- **Background Flush**:
  - `TrackerLogBatchWriterService` (`BackgroundService`) chạy 3 vòng lặp song song độc lập, tự động gom batch theo số lượng hoặc timer để đẩy xuống `ITrackerLogBatchSink` (`ClickHouseKafkaTrackerLogSink`).

---

## 2. ClickHouse MergeTree Partitioning, TTL & Materialized Views

- **Bảng chính `system_log` (`SqlScripts/init_tables_clickhouse.sql`)**:
  - Engine: `ReplacingMergeTree(created_at)` với đầy đủ cột cấu trúc (`trace_id`, `correlation_id`, `service_name`, `action_name`, `category`, `severity_bucket`, `is_success`, `has_warning`, `status_code`, `duration_ms`, `query_code`, `error_code`, `error_message`, `input_payload`, `output_summary`, `client_ip`, `account_id`, `process_uid`).
  - **Phân vùng & Sắp xếp**: `PARTITION BY (toYYYYMM(created_at), severity_bucket)` và `ORDER BY (severity_bucket, service_name, event_date, created_at, id)`.
  - **Nén & Chỉ mục phụ**: Nén `ZSTD` giảm dung lượng lưu trữ; gắn chỉ mục `BloomFilter` / `TokenBF` cho `trace_id`, `query_code`, `error_code`, `source` để truy vết siêu tốc.
  - **Chính sách lưu giữ TTL theo mức độ**: `normal` **14 ngày**, `warning` **60 ngày**, `error` **180 ngày**.
- **Materialized View `mv_system_log_1m_stats`**:
  - Dùng engine `SummingMergeTree` tổng hợp sẵn số lượng log theo cửa sổ 1 phút (`severity_bucket`, `service_name`, `category`), giúp truy vấn dashboard Grafana đạt độ trễ mili-giây.

---

## 3. Định Tuyến Kafka 3 Topic Tùy Chọn (Optional Kafka 3-Topic Routing)

- Khi `IKafkaProducer` được đăng ký trong DI (`IsUseKafka: true`), `ClickHouseKafkaTrackerLogSink` phát song song từng batch đã phân nhóm lên 3 topic tách biệt theo mức độ:
  - `npon.logs.error`
  - `npon.logs.warning`
  - `npon.logs.normal`
- Cho phép hệ thống SIEM hoặc cảnh báo sự cố tiêu thụ trực tiếp luồng `npon.logs.error` theo thời gian thực mà không phải lọc qua hàng triệu log `normal`.

---

## 4. Giám Sát Prometheus `/metrics`, Kubernetes & Cảnh Báo Grafana

- **Endpoint `/metrics` (`TrackerLogMetrics`)**:
  - `Program.cs` mở `app.MapGet("/metrics", () => Results.Text(TrackerLogMetrics.Collect(), "text/plain; version=0.0.4")).AllowAnonymous()` để Prometheus scrape định kỳ.
  - Các chỉ số bắt buộc theo nhãn `severity_bucket` (`error` / `warning` / `normal`) và `category`:
    * `npon_tracker_logs_ingested_total{severity_bucket,category}`
    * `npon_tracker_logs_persisted_total{severity_bucket}`
    * `npon_tracker_logs_dropped_total{severity_bucket}`
    * `npon_tracker_queue_depth{severity_bucket}`
    * `npon_tracker_batch_flush_duration_ms{severity_bucket}`
    * `npon_tracker_batch_flush_count_total{severity_bucket}`
- **Triển khai Kubernetes & Grafana (`Kubernetes/03-search-observability/`, `05-microservices/tracker-service.yaml`)**:
  - `tracker-service.yaml` chạy mô hình **Headless Service (`clusterIP: None`)** với Envoy Sidecar `:15443`, Healthz `:15021`, ứng dụng bind `127.0.0.1:40003` và `InterServiceAllowedIdentities: "SSO,AccountService,TrackerService"`.
  - `monitoring-stack.yaml` cấu hình job scrape `tracker-service`, dashboard `npon-tracker-logs-dashboard.json`, và các **Alert Rules** trọng yếu:
    * `HighTrackerErrorRate`: Tỷ lệ log lỗi tăng đột biến.
    * `TrackerErrorLogsDropped`: Cảnh báo khẩn khi `npon_tracker_logs_dropped_total{severity_bucket="error"} > 0`.
    * `TrackerErrorQueueBacklog`: Cảnh báo nghẽn khi `npon_tracker_queue_depth{severity_bucket="error"} > 5000`.

---

## 5. QUY CHUẨN BẮT BUỘC: Truy Vấn Đọc ClickHouse Qua `GeneralService` (`ETrackerQueryCode`)

- **Cấm Hardcode SQL ClickHouse trong Business/Adapter**:
  - Mọi câu lệnh đọc, tìm kiếm theo `trace_id`, lọc theo `severity_bucket` hoặc thống kê từ `mv_system_log_1m_stats` trong `SystemLogStorageAdapter` (`ISystemLogStorageAdapter`) **BẮT BUỘC** phải giải quyết thông qua `FldMasterProtoService.FldMasterProtoServiceClient` (`NpOn.General.Proto`) kèm L1 `ConcurrentDictionary` cache.
- **Bộ Enum Truy Vấn Định Kiểu Mạnh (`ETrackerQueryCode`)**:
  - `SystemLogSearchBySeverity` → `"tracker_system_log_search_by_severity"`
  - `SystemLogSearchByTrace` → `"tracker_system_log_search_by_trace"`
  - `SystemLogStatsByMinute` → `"tracker_system_log_stats_by_minute"`
  - Toàn bộ template ClickHouse SQL của 3 mã trên phải được quản lý và seed tập trung qua `PgSQLTable/general_tracker_queries.sql` và đồng bộ bằng `deploy-queries.ps1`.

---

## 6. Liên Kết Tương Quan Liên Dịch Vụ & Dự Phòng (`observability-logging-correlation`)

- Các quy chuẩn phía thượng nguồn (**Gateway / Microservices / `NpOn.TrackerLogAppExtUse`**) như lan truyền W3C `traceparent` (`TraceId`/`SpanId`), chuẩn `CorrelationId`, `[LoggerMessage]` zero-allocation, `SensitiveDataMasker`, **Dual-Tier Resilience** (*Chịu lỗi hai tầng* với NDJSON WAL / DLQ khi `TrackerService` gián đoạn), và **Prometheus Exemplars** được quy định chi tiết tại [observability-logging-correlation](../observability-logging-correlation/SKILL.md).
- Lưu ý vận hành `NpOn.TrackerService`:
  - Tách bạch cổng Kestrel gRPC HTTP/2 (`40003`) với cổng Prometheus `/metrics` HTTP/1.1 (`40013`) bind `ListenAnyIP` (tránh `127.0.0.1` chặn scrape từ Pod Prometheus).
  - Bảo đảm tên cột `mv_system_log_1m_stats` (`bucket_minute`, `total_count`) và ánh xạ `SystemLogRModel` (`ProcessUid`, `CreatedAt`) khớp 100% với `init_tables_clickhouse.sql` và dashboard Grafana.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Backpressure / Load Shedding** | Điều tiết áp lực ngược / Xả tải có chọn lọc | Áp dụng `DropOldest` trên kênh `Normal` khi bùng nổ log để bảo vệ kênh `Error` và `Warning`. |
| **BloomFilter / TokenBF Index** | Chỉ mục lọc xác suất Bloom / Token | Chỉ mục phụ của ClickHouse giúp tăng tốc truy vấn tìm kiếm `trace_id`, `query_code`, `error_code`. |
| **Bounded Channel** | Kênh đệm giới hạn dung lượng | Hàng đợi lock-free trong RAM giới hạn số phần tử để chống tràn bộ nhớ (OOM) khi ClickHouse chậm. |
| **Fire-and-Forget** | Ghi bất đồng bộ không chờ phản hồi | `PushLogs` chỉ đưa vào hàng đợi và trả về ngay, tách biệt độ trễ lưu trữ khỏi luồng RPC. |
| **Headless Service** | Dịch vụ Kubernetes không IP ảo | Service `clusterIP: None` cho phép Prometheus scrape từng Pod và Envoy cân bằng tải gRPC L7. |
| **Materialized View (`SummingMergeTree`)** | Bảng tổng hợp tự động theo luồng ghi | `mv_system_log_1m_stats` tự động cộng dồn thống kê log theo phút ngay khi ClickHouse nhận batch. |
| **Micro-batching** | Gom lô kích thước nhỏ theo thời gian | Gom `200`/`500`/`2000` bản ghi hoặc theo timer `250ms`/`1000ms`/`2500ms` trước khi flush OLAP. |
| **OLAP (Online Analytical Processing)** | Xử lý phân tích dữ liệu lớn trực tuyến | Hệ lưu trữ dạng cột ClickHouse tối ưu nén `ZSTD` và thống kê log hàng tỷ bản ghi. |
| **Partition Isolation** | Cô lập tải theo phân vùng mức độ | Tách 3 hàng đợi và 3 worker độc lập cho `Error`, `Warning`, `Normal` để không chèn ép lẫn nhau. |
| **ReplacingMergeTree** | Engine bảng hợp nhất khử trùng lặp | Engine ClickHouse cho phép phân vùng theo `(toYYYYMM(created_at), severity_bucket)` và tự gọn dữ liệu nền. |
| **Severity Bucket** | Phân vùng mức độ nghiêm trọng | Nhóm phân loại `Normal (1)`, `Warning (2)`, `Error (3)` xuyên suốt từ Middleware tới ClickHouse/Kafka. |
| **TTL (Time To Live)** | Thời gian sống lưu trữ dữ liệu | Tự động xóa dữ liệu cũ theo phân vùng mức độ (`normal` 14d, `warning` 60d, `error` 180d). |
