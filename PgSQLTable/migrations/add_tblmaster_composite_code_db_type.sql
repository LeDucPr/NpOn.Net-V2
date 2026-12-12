-- Idempotent migration: switch public.tblmaster from single-column code uniqueness
-- to composite (code, db_type) uniqueness and enforce db_type NOT NULL (R2),
-- plus P3 ReadPrimary (2) reclassification for strong-consistency Account queries.

BEGIN;

UPDATE public.tblmaster
SET db_type = 3
WHERE db_type IS NULL OR db_type <= 0;

ALTER TABLE public.tblmaster
    ALTER COLUMN db_type SET NOT NULL;

ALTER TABLE public.tblmaster
    DROP CONSTRAINT IF EXISTS uq_tblmaster_code;

ALTER TABLE public.tblmaster
    DROP CONSTRAINT IF EXISTS uq_tblmaster_execfunc;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'uq_tblmaster_code_db_type'
          AND conrelid = 'public.tblmaster'::regclass
    ) THEN
        ALTER TABLE public.tblmaster
            ADD CONSTRAINT uq_tblmaster_code_db_type UNIQUE (code, db_type);
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'uq_tblmaster_execfunc_db_type'
          AND conrelid = 'public.tblmaster'::regclass
    ) THEN
        ALTER TABLE public.tblmaster
            ADD CONSTRAINT uq_tblmaster_execfunc_db_type UNIQUE (execfunc, db_type);
    END IF;
END $$;

DROP INDEX IF EXISTS public.idx_tblmaster_code;

CREATE INDEX IF NOT EXISTS idx_tblmaster_code_db_type
    ON public.tblmaster USING btree (code, db_type);

-- P3: Reclassify strong-consistency Account reads to ReadPrimary (2)
UPDATE public.tblmaster
SET access_mode = 2
WHERE code IN (
    'account_group_permission_get_list_code_by_group_ids',
    'account_info_active_get_by_ids'
);

COMMIT;
