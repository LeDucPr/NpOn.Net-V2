CREATE TABLE IF NOT EXISTS system_log (
    id UUID DEFAULT generateUUIDv4(),
    created_at DateTime64(3) CODEC(Delta, ZSTD(1)),
    event_date Date MATERIALIZED toDate(created_at) CODEC(DoubleDelta, ZSTD(1)),
    level UInt8 CODEC(ZSTD(1)),
    log_type Int16 CODEC(ZSTD(1)),
    source String DEFAULT '' CODEC(ZSTD(1)),
    message String DEFAULT '' CODEC(ZSTD(3)),
    process_uid Nullable(UUID),
    trace_id String DEFAULT '' CODEC(ZSTD(1)),
    correlation_id String DEFAULT '' CODEC(ZSTD(1)),
    service_name LowCardinality(String) DEFAULT '' CODEC(ZSTD(1)),
    action_name LowCardinality(String) DEFAULT '' CODEC(ZSTD(1)),
    category Int32 DEFAULT 0 CODEC(T64, ZSTD(1)),
    severity_bucket Int32 DEFAULT 1 CODEC(T64, ZSTD(1)),
    is_success Bool DEFAULT false,
    has_warning Bool DEFAULT false,
    status_code Int32 DEFAULT 0 CODEC(T64, ZSTD(1)),
    duration_ms Float64 DEFAULT 0 CODEC(Gorilla, ZSTD(1)),
    query_code LowCardinality(String) DEFAULT '' CODEC(ZSTD(1)),
    error_code LowCardinality(String) DEFAULT '' CODEC(ZSTD(1)),
    error_message String DEFAULT '' CODEC(ZSTD(3)),
    input_payload String DEFAULT '' CODEC(ZSTD(3)),
    output_summary String DEFAULT '' CODEC(ZSTD(3)),
    client_ip String DEFAULT '' CODEC(ZSTD(1)),
    account_id String DEFAULT '' CODEC(ZSTD(1)),
    span_id String DEFAULT '' CODEC(ZSTD(1)),
    parent_span_id String DEFAULT '' CODEC(ZSTD(1)),
    target_service LowCardinality(String) DEFAULT '' CODEC(ZSTD(1)),
    target_endpoint String DEFAULT '' CODEC(ZSTD(1)),
    attributes_json String DEFAULT '' CODEC(ZSTD(3)),

    INDEX idx_log_type log_type TYPE minmax GRANULARITY 3,
    INDEX idx_date event_date TYPE minmax GRANULARITY 3,
    INDEX idx_trace_id trace_id TYPE bloom_filter(0.01) GRANULARITY 4,
    INDEX idx_span_id span_id TYPE bloom_filter(0.01) GRANULARITY 4,
    INDEX idx_parent_span_id parent_span_id TYPE bloom_filter(0.01) GRANULARITY 4,
    INDEX idx_query_code query_code TYPE bloom_filter(0.01) GRANULARITY 4,
    INDEX idx_error_code error_code TYPE bloom_filter(0.01) GRANULARITY 4,
    INDEX idx_source source TYPE tokenbf_v1(32768, 3, 0) GRANULARITY 4
) ENGINE = ReplacingMergeTree(created_at)
PARTITION BY (toYYYYMM(created_at), severity_bucket)
ORDER BY (severity_bucket, service_name, event_date, created_at, id)
TTL toDateTime(created_at) + INTERVAL 14 DAY DELETE WHERE severity_bucket = 1,
    toDateTime(created_at) + INTERVAL 60 DAY DELETE WHERE severity_bucket = 2,
    toDateTime(created_at) + INTERVAL 180 DAY DELETE WHERE severity_bucket = 3
SETTINGS index_granularity = 8192, ttl_only_drop_parts = 1;

-- Idempotent additive migration for existing ClickHouse volumes
ALTER TABLE system_log ADD COLUMN IF NOT EXISTS span_id String DEFAULT '' CODEC(ZSTD(1));
ALTER TABLE system_log ADD COLUMN IF NOT EXISTS parent_span_id String DEFAULT '' CODEC(ZSTD(1));
ALTER TABLE system_log ADD COLUMN IF NOT EXISTS target_service LowCardinality(String) DEFAULT '' CODEC(ZSTD(1));
ALTER TABLE system_log ADD COLUMN IF NOT EXISTS target_endpoint String DEFAULT '' CODEC(ZSTD(1));
ALTER TABLE system_log ADD COLUMN IF NOT EXISTS attributes_json String DEFAULT '' CODEC(ZSTD(3));

CREATE MATERIALIZED VIEW IF NOT EXISTS mv_system_log_1m_stats
ENGINE = SummingMergeTree()
PARTITION BY (toYYYYMM(bucket_minute), severity_bucket)
ORDER BY (severity_bucket, service_name, category, bucket_minute)
TTL bucket_minute + INTERVAL 180 DAY DELETE
SETTINGS index_granularity = 8192
AS SELECT
    toStartOfMinute(created_at) AS bucket_minute,
    severity_bucket,
    service_name,
    category,
    count() AS total_count,
    countIf(severity_bucket = 3) AS error_count,
    countIf(severity_bucket = 2) AS warning_count,
    sum(duration_ms) AS total_duration_ms
FROM system_log
GROUP BY
    bucket_minute,
    severity_bucket,
    service_name,
    category;
