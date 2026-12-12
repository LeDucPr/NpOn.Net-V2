-- Idempotent migration: add access_mode column to public.tblmaster, refresh public.vw_query_master,
-- and backfill all 133 configured queries with strongly-typed EQueryAccessMode values:
--   0 = Unspecified (fail-safe Primary)
--   1 = Read        (Replica-eligible pure read)
--   2 = ReadPrimary (Strong-consistency read -> Primary)
--   3 = Write       (DML / DDL / Writable CTE -> Primary)

BEGIN;

ALTER TABLE public.tblmaster
    ADD COLUMN IF NOT EXISTS access_mode integer NOT NULL DEFAULT 0;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'ck_tblmaster_access_mode'
          AND conrelid = 'public.tblmaster'::regclass
    ) THEN
        ALTER TABLE public.tblmaster
            ADD CONSTRAINT ck_tblmaster_access_mode CHECK (access_mode IN (0, 1, 2, 3));
    END IF;
END $$;

DROP VIEW IF EXISTS public.vw_query_master;

CREATE VIEW public.vw_query_master AS
SELECT tbl.id AS tbl_id,
       tbl.code AS tbl_code,
       tbl.description AS query_desc,
       tbl.execfunc AS exec_func,
       tbl.query,
       tbl.exectype AS exec_type,
       tbl.service_name,
       tbl.db_type,
       tbl.access_mode,
       fld.id AS fld_id,
       fld.order_sort,
       fld.field_name,
       fld.field_type,
       fld.field_type_string
FROM public.tblmaster tbl
LEFT JOIN public.fld_query_master fld ON fld.tblmaster_id = tbl.id;

-- Default pure SELECT queries to 1 (Read), except ExecFunc without verified body (0), ReadPrimary (2), and Write (3).
UPDATE public.tblmaster
SET access_mode = 1
WHERE access_mode = 0
  AND exectype = 1;

-- 3 = Write (DML, DDL, Writable CTE)
UPDATE public.tblmaster
SET access_mode = 3
WHERE code IN (
    'user_answer_add',
    'user_answer_update',
    'survey_insert_user_answer',
    'survey_result_insert',
    'account_exception_controller_delete_old_version_by_host_code',
    'ensure_locale_partitions',
    'account_login_info_to_hist'
);

-- 2 = ReadPrimary (Strong-consistency Auth / RBAC / RYOW / RMW / Uniqueness lookups)
UPDATE public.tblmaster
SET access_mode = 2
WHERE code IN (
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'survey_calc_score',
    'account_permission_controller_get_by_codes',
    'account_login_info_get_by_session_id',
    'account_login_info_get_by_refresh_token',
    'account_login_info_get_by_account_id',
    'account_get_by_id',
    'account_get_by_username_and_password',
    'account_get_by_username_or_phone_number_or_email',
    'account_exception_controller_get_by_account_id',
    'account_get_by_ids',
    'account_group_get_by_group_ids',
    'account_info_active_get_by_id',
    'account_info_active_get_by_ids',
    'account_group_permission_get_list_code_by_group_ids',
    'account_addresses_default_get_by_account_ids',
    'menu_check_existed_title_key',
    'account_login_info_get_by_last_sync_date'
);

-- 0 = Unspecified (ExecFunc whose DB body is outside repo -> fail-safe Primary until verified)
UPDATE public.tblmaster
SET access_mode = 0
WHERE code IN (
    'sp_dyn_patient_rank_search',
    'sp_dynamic_patient_visit_sreach',
    'get_by_user_or_survey_history'
);

-- 1 = Read (ClickHouse Tracker queries)
UPDATE public.tblmaster
SET access_mode = 1
WHERE code IN (
    'tracker_system_log_search_by_severity',
    'tracker_system_log_search_by_trace',
    'tracker_system_log_stats_by_minute'
);

COMMIT;
