-- ==============================================================================
-- NpOn.Saga: Canonical Distributed Lock-Free Saga Schema (V001)
-- Supports Transactional Outbox (with Head-of-Line Causal Ordering & PENDING_DLQ),
-- Inbox Causality Guard, Dead Letter Queue (DLQ), and Delta-Only Binary Audit.
-- Idempotent for both fresh installations and upgrades from legacy init_saga_schema.sql.
-- ==============================================================================

-- 1. Transactional Outbox with Causal Key Hash & Monotonic Sequence
CREATE TABLE IF NOT EXISTS public.saga_outbox (
    outbox_id BIGSERIAL PRIMARY KEY,
    saga_id UUID NOT NULL,
    entity_type VARCHAR(128) NOT NULL,
    key_hash BIGINT NOT NULL DEFAULT 0,
    entity_key VARCHAR(128) NOT NULL,
    pre_version BIGINT NOT NULL,
    post_version BIGINT NOT NULL,
    sequence_number BIGINT NOT NULL,
    event_type VARCHAR(128) NOT NULL,
    payload_json JSONB NOT NULL,
    status VARCHAR(32) NOT NULL DEFAULT 'NEW',
    retry_count INT NOT NULL DEFAULT 0,
    error_code INT NULL,
    last_error TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    published_at TIMESTAMPTZ NULL,
    processed_at TIMESTAMPTZ NULL,
    CONSTRAINT chk_saga_outbox_status CHECK (status IN ('NEW', 'PROCESSING', 'PUBLISHED', 'FAILED', 'PENDING_DLQ', 'DEAD_LETTER'))
);

-- 2. Inbox Entity State (Causality Guard)
CREATE TABLE IF NOT EXISTS public.saga_inbox_entity_state (
    entity_type VARCHAR(128) NOT NULL,
    key_hash BIGINT NOT NULL,
    composite_key VARCHAR(128) NOT NULL,
    last_applied_version BIGINT NOT NULL DEFAULT 0,
    last_message_id VARCHAR(128) NOT NULL,
    is_quarantined BOOLEAN NOT NULL DEFAULT FALSE,
    retry_count INT NOT NULL DEFAULT 0,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (entity_type, key_hash)
);

-- 3. Inbox Dead Letter Queue (Poison / Causality Gap Messages)
CREATE TABLE IF NOT EXISTS public.saga_inbox_dead_letter (
    dlq_id BIGSERIAL PRIMARY KEY,
    message_id VARCHAR(128) NOT NULL,
    entity_type VARCHAR(128) NOT NULL,
    key_hash BIGINT NOT NULL,
    composite_key VARCHAR(128) NOT NULL,
    pre_version BIGINT NOT NULL DEFAULT 0,
    failed_version BIGINT NOT NULL,
    payload_json JSONB NOT NULL,
    exception_type VARCHAR(256) NOT NULL,
    exception_message TEXT NOT NULL,
    error_code INT NOT NULL DEFAULT 535,
    retry_count INT NOT NULL,
    status VARCHAR(32) NOT NULL DEFAULT 'UNRESOLVED',
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    resolved_at TIMESTAMPTZ NULL
);

-- 4. High-Throughput Delta Entity Audit (NpgsqlBinaryImporter COPY target)
CREATE TABLE IF NOT EXISTS public.saga_entity_audit (
    audit_id BIGSERIAL PRIMARY KEY,
    saga_id UUID NOT NULL,
    entity_type VARCHAR(128) NOT NULL,
    key_hash BIGINT NOT NULL,
    composite_key VARCHAR(128) NOT NULL,
    operation VARCHAR(16) NOT NULL,
    from_version BIGINT NOT NULL,
    to_version BIGINT NOT NULL,
    changed_fields_json JSONB NULL,
    actor_id VARCHAR(128) NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- 5. Idempotent Upgrade Block for Legacy Installations (before creating new indexes)
DO $$
BEGIN
    -- saga_outbox upgrades
    ALTER TABLE public.saga_outbox ADD COLUMN IF NOT EXISTS key_hash BIGINT NOT NULL DEFAULT 0;
    ALTER TABLE public.saga_outbox ADD COLUMN IF NOT EXISTS error_code INT NULL;
    ALTER TABLE public.saga_outbox ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP;
    ALTER TABLE public.saga_outbox ADD COLUMN IF NOT EXISTS published_at TIMESTAMPTZ NULL;
    ALTER TABLE public.saga_outbox ADD COLUMN IF NOT EXISTS processed_at TIMESTAMPTZ NULL;

    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_outbox' AND column_name = 'entity_type'
          AND character_maximum_length < 128
    ) THEN
        ALTER TABLE public.saga_outbox ALTER COLUMN entity_type TYPE VARCHAR(128);
    END IF;

    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_outbox' AND column_name = 'status'
          AND character_maximum_length < 32
    ) THEN
        ALTER TABLE public.saga_outbox ALTER COLUMN status TYPE VARCHAR(32);
    END IF;

    ALTER TABLE public.saga_outbox DROP CONSTRAINT IF EXISTS chk_saga_outbox_status;
    ALTER TABLE public.saga_outbox ADD CONSTRAINT chk_saga_outbox_status
        CHECK (status IN ('NEW', 'PROCESSING', 'PUBLISHED', 'FAILED', 'PENDING_DLQ', 'DEAD_LETTER'));

    -- saga_inbox_entity_state upgrades
    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_inbox_entity_state' AND column_name = 'entity_type'
          AND character_maximum_length < 128
    ) THEN
        ALTER TABLE public.saga_inbox_entity_state ALTER COLUMN entity_type TYPE VARCHAR(128);
    END IF;
    ALTER TABLE public.saga_inbox_entity_state ALTER COLUMN last_applied_version SET DEFAULT 0;

    -- saga_inbox_dead_letter upgrades
    ALTER TABLE public.saga_inbox_dead_letter ADD COLUMN IF NOT EXISTS pre_version BIGINT NOT NULL DEFAULT 0;
    ALTER TABLE public.saga_inbox_dead_letter ADD COLUMN IF NOT EXISTS error_code INT NOT NULL DEFAULT 535;
    ALTER TABLE public.saga_inbox_dead_letter ADD COLUMN IF NOT EXISTS resolved_at TIMESTAMPTZ NULL;

    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_inbox_dead_letter' AND column_name = 'entity_type'
          AND character_maximum_length < 128
    ) THEN
        ALTER TABLE public.saga_inbox_dead_letter ALTER COLUMN entity_type TYPE VARCHAR(128);
    END IF;

    -- saga_entity_audit upgrades
    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_entity_audit' AND column_name = 'entity_type'
          AND character_maximum_length < 128
    ) THEN
        ALTER TABLE public.saga_entity_audit ALTER COLUMN entity_type TYPE VARCHAR(128);
    END IF;

    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'saga_entity_audit' AND column_name = 'actor_id'
          AND character_maximum_length < 128
    ) THEN
        ALTER TABLE public.saga_entity_audit ALTER COLUMN actor_id TYPE VARCHAR(128);
    END IF;

    -- Replace legacy 1-column idx_outbox_status (status) with canonical (status, outbox_id)
    IF EXISTS (
        SELECT 1
        FROM pg_index i
        JOIN pg_class c ON c.oid = i.indexrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public'
          AND c.relname = 'idx_outbox_status'
          AND i.indnatts = 1
    ) THEN
        DROP INDEX IF EXISTS public.idx_outbox_status;
    END IF;
END $$;

-- 6. Canonical Indexes
CREATE INDEX IF NOT EXISTS idx_outbox_status ON public.saga_outbox (status, outbox_id);
CREATE INDEX IF NOT EXISTS idx_outbox_seq ON public.saga_outbox (entity_key, sequence_number);
CREATE INDEX IF NOT EXISTS idx_outbox_causal ON public.saga_outbox (entity_type, key_hash, outbox_id);
CREATE INDEX IF NOT EXISTS idx_outbox_stale_processing ON public.saga_outbox (updated_at) WHERE status = 'PROCESSING';

CREATE INDEX IF NOT EXISTS idx_inbox_key ON public.saga_inbox_entity_state (composite_key);

CREATE INDEX IF NOT EXISTS idx_dlq_status ON public.saga_inbox_dead_letter (status);
CREATE INDEX IF NOT EXISTS idx_dlq_entity ON public.saga_inbox_dead_letter (entity_type, composite_key);
CREATE INDEX IF NOT EXISTS idx_dlq_entity_hash ON public.saga_inbox_dead_letter (entity_type, key_hash, status);

CREATE INDEX IF NOT EXISTS idx_audit_key_ver ON public.saga_entity_audit (entity_type, key_hash, to_version);
CREATE INDEX IF NOT EXISTS idx_audit_created ON public.saga_entity_audit (created_at);
