-- Seed query templates for TrackerService ClickHouse reads into QueryService (tblmaster / fld_query_master)
-- DatabaseType: 9 (EDb.ClickHouse), ExecType: 1 (EExecType.Query), AccessMode: 1 (EQueryAccessMode.Read)
-- Parameter FieldType values map to Common.Extensions.NpOn.CommonEnums.DatabaseEnums.EClickHouseDbType:
--   3  = EClickHouseDbType.Int32
--   12 = EClickHouseDbType.String
--   17 = EClickHouseDbType.DateTime64

BEGIN;

-- 1. tracker_system_log_search_by_severity
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0000-7000-8000-000000000101',
    'tracker_system_log_search_by_severity',
    'Search ClickHouse system_log entries partitioned by severity_bucket and time range',
    NULL,
    $sql$SELECT
    id,
    created_at,
    event_date,
    level,
    log_type,
    source,
    message,
    process_uid,
    trace_id,
    correlation_id,
    service_name,
    action_name,
    category,
    severity_bucket,
    is_success,
    has_warning,
    status_code,
    duration_ms,
    query_code,
    error_code,
    error_message,
    input_payload,
    output_summary,
    client_ip,
    account_id,
    span_id,
    parent_span_id,
    target_service,
    target_endpoint,
    attributes_json
FROM system_log
WHERE severity_bucket = @severity_bucket
  AND created_at >= @from_utc
  AND created_at <= @to_utc
  AND (@service_name = '' OR service_name = @service_name)
ORDER BY created_at DESC
LIMIT @limit OFFSET @offset$sql$,
    1,
    'TrackerService.SystemLogStorageAdapter',
    9,
    1
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'tracker_system_log_search_by_severity' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0000-7000-8001-000000000101'::uuid, 'Parameter @severity_bucket', 'severity_bucket', 3, 'EClickHouseDbType.Int32', 0),
    ('01960000-0000-7000-8001-000000000102'::uuid, 'Parameter @from_utc', 'from_utc', 17, 'EClickHouseDbType.DateTime64', 1),
    ('01960000-0000-7000-8001-000000000103'::uuid, 'Parameter @to_utc', 'to_utc', 17, 'EClickHouseDbType.DateTime64', 2),
    ('01960000-0000-7000-8001-000000000104'::uuid, 'Parameter @service_name', 'service_name', 12, 'EClickHouseDbType.String', 3),
    ('01960000-0000-7000-8001-000000000105'::uuid, 'Parameter @limit', 'limit', 3, 'EClickHouseDbType.Int32', 4),
    ('01960000-0000-7000-8001-000000000106'::uuid, 'Parameter @offset', 'offset', 3, 'EClickHouseDbType.Int32', 5)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'tracker_system_log_search_by_severity' AND t.db_type = 9;

-- 2. tracker_system_log_search_by_trace
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0000-7000-8000-000000000102',
    'tracker_system_log_search_by_trace',
    'Search ClickHouse system_log entries by distributed trace_id',
    NULL,
    $sql$SELECT
    id,
    created_at,
    event_date,
    level,
    log_type,
    source,
    message,
    process_uid,
    trace_id,
    correlation_id,
    service_name,
    action_name,
    category,
    severity_bucket,
    is_success,
    has_warning,
    status_code,
    duration_ms,
    query_code,
    error_code,
    error_message,
    input_payload,
    output_summary,
    client_ip,
    account_id,
    span_id,
    parent_span_id,
    target_service,
    target_endpoint,
    attributes_json
FROM system_log
WHERE trace_id = @trace_id
ORDER BY created_at ASC$sql$,
    1,
    'TrackerService.SystemLogStorageAdapter',
    9,
    1
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'tracker_system_log_search_by_trace' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0000-7000-8001-000000000201'::uuid, 'Parameter @trace_id', 'trace_id', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'tracker_system_log_search_by_trace' AND t.db_type = 9;

-- 3. tracker_system_log_stats_by_minute
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0000-7000-8000-000000000103',
    'tracker_system_log_stats_by_minute',
    'Aggregate 1-minute system_log statistics from mv_system_log_1m_stats',
    NULL,
    $sql$SELECT
    bucket_minute,
    severity_bucket,
    service_name,
    category,
    sum(total_count) AS total_count,
    sum(error_count) AS error_count,
    sum(warning_count) AS warning_count,
    sum(total_duration_ms) AS total_duration_ms
FROM mv_system_log_1m_stats
WHERE bucket_minute >= @from_utc
  AND bucket_minute <= @to_utc
  AND (@severity_bucket = 0 OR severity_bucket = @severity_bucket)
  AND (@service_name = '' OR service_name = @service_name)
GROUP BY bucket_minute, severity_bucket, service_name, category
ORDER BY bucket_minute DESC$sql$,
    1,
    'TrackerService.SystemLogStorageAdapter',
    9,
    1
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'tracker_system_log_stats_by_minute' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0000-7000-8001-000000000301'::uuid, 'Parameter @from_utc', 'from_utc', 17, 'EClickHouseDbType.DateTime64', 0),
    ('01960000-0000-7000-8001-000000000302'::uuid, 'Parameter @to_utc', 'to_utc', 17, 'EClickHouseDbType.DateTime64', 1),
    ('01960000-0000-7000-8001-000000000303'::uuid, 'Parameter @severity_bucket', 'severity_bucket', 3, 'EClickHouseDbType.Int32', 2),
    ('01960000-0000-7000-8001-000000000304'::uuid, 'Parameter @service_name', 'service_name', 12, 'EClickHouseDbType.String', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'tracker_system_log_stats_by_minute' AND t.db_type = 9;

COMMIT;
