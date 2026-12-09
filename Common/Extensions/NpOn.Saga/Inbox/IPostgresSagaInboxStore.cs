using Common.Extensions.NpOn.CommonEnums;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Common.Extensions.NpOn.Saga;

public sealed class SagaInboxOptions
{
    public int MaxRetryBeforeDeadLetter { get; set; } = 3;
}

public sealed record SagaInboxEnvelope(
    string EntityType,
    string EntityKey,
    string MessageId,
    long PreVersion,
    long PostVersion,
    string PayloadJson);

public sealed record SagaInboxProcessOutcome(
    ESagaInboxProcessingResult Result,
    EErrorCode? ErrorCode,
    long? DlqId,
    long CurrentAppliedVersion,
    string? Reason);

/// <summary>
/// Persistent PostgreSQL Transactional Inbox store backed by <c>public.saga_inbox_entity_state</c>
/// and <c>public.saga_inbox_dead_letter</c>. Enforces strict causal ordering, 64-bit <c>key_hash</c>
/// collision protection (<c>composite_key</c> equality check), bounded retry quarantine, and DLQ replay.
/// </summary>
public interface IPostgresSagaInboxStore
{
    Task<SagaInboxProcessOutcome> ProcessAsync(
        SagaInboxEnvelope envelope,
        Func<CancellationToken, Task>? applyMutationAsync = null,
        int? maxRetries = null,
        bool allowQuarantinedGapFill = false,
        CancellationToken ct = default);

    Task<SagaInboxProcessOutcome> ProcessAsync(
        SagaInboxEnvelope envelope,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? applyMutationInTxAsync,
        int? maxRetries = null,
        bool allowQuarantinedGapFill = false,
        CancellationToken ct = default);

    Task<SagaInboxProcessOutcome> ReplayDeadLetterAsync(
        long dlqId,
        Func<string, CancellationToken, Task>? applyMutationAsync = null,
        CancellationToken ct = default);

    Task<SagaInboxProcessOutcome> ReplayDeadLetterAsync(
        long dlqId,
        Func<string, NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? applyMutationInTxAsync,
        CancellationToken ct = default);
}

public sealed class PostgresSagaInboxStore : IPostgresSagaInboxStore
{
    private readonly IPostgresFactoryWrapper? _postgresFactory;
    private readonly SagaInboxOptions _options;
    private readonly ILogger<PostgresSagaInboxStore>? _logger;

    public PostgresSagaInboxStore(
        IPostgresFactoryWrapper? postgresFactory = null,
        SagaInboxOptions? options = null,
        ILogger<PostgresSagaInboxStore>? logger = null)
    {
        _postgresFactory = postgresFactory;
        _options = options ?? new SagaInboxOptions();
        _logger = logger;
    }

    public Task<SagaInboxProcessOutcome> ProcessAsync(
        SagaInboxEnvelope envelope,
        Func<CancellationToken, Task>? applyMutationAsync = null,
        int? maxRetries = null,
        bool allowQuarantinedGapFill = false,
        CancellationToken ct = default)
    {
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? adapter = applyMutationAsync == null
            ? null
            : (_, _, token) => applyMutationAsync(token);
        return ProcessAsync(envelope, adapter, maxRetries, allowQuarantinedGapFill, ct);
    }

    public async Task<SagaInboxProcessOutcome> ProcessAsync(
        SagaInboxEnvelope envelope,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? applyMutationInTxAsync,
        int? maxRetries = null,
        bool allowQuarantinedGapFill = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (_postgresFactory == null)
            throw new InvalidOperationException("IPostgresFactoryWrapper is required for PostgresSagaInboxStore.");

        int effectiveMaxRetries = Math.Max(1, maxRetries ?? _options.MaxRetryBeforeDeadLetter);
        string entityType = string.IsNullOrWhiteSpace(envelope.EntityType) ? "unknown" : envelope.EntityType.Trim();
        string compositeKey = envelope.EntityKey ?? string.Empty;
        long keyHash = SagaKeyHasher.Hash64(compositeKey.AsSpan());
        string messageId = string.IsNullOrWhiteSpace(envelope.MessageId) ? Guid.NewGuid().ToString("D") : envelope.MessageId;
        string payloadJson = string.IsNullOrWhiteSpace(envelope.PayloadJson) ? "{}" : envelope.PayloadJson;

        return await _postgresFactory.ExecuteInTransactionAsync(async (conn, tx, token) =>
        {
            const string seedSql = """
                INSERT INTO public.saga_inbox_entity_state (
                    entity_type, key_hash, composite_key, last_applied_version, last_message_id,
                    is_quarantined, retry_count, updated_at
                )
                VALUES (
                    @entity_type, @key_hash, @composite_key, 0, @msg_id,
                    FALSE, 0, CURRENT_TIMESTAMP
                )
                ON CONFLICT (entity_type, key_hash) DO NOTHING;
                """;

            await using (var seedCmd = new NpgsqlCommand(seedSql, conn, tx))
            {
                seedCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                seedCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                seedCmd.Parameters.Add(new NpgsqlParameter("composite_key", NpgsqlDbType.Varchar) { Value = compositeKey });
                seedCmd.Parameters.Add(new NpgsqlParameter("msg_id", NpgsqlDbType.Varchar) { Value = messageId });
                await seedCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            const string selectSql = """
                SELECT composite_key, last_applied_version, last_message_id, is_quarantined, retry_count
                FROM public.saga_inbox_entity_state
                WHERE entity_type = @entity_type AND key_hash = @key_hash
                FOR UPDATE;
                """;

            string dbCompositeKey;
            long dbLastAppliedVersion;
            bool dbIsQuarantined;
            int dbRetryCount;

            await using (var selCmd = new NpgsqlCommand(selectSql, conn, tx))
            {
                selCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                selCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                await using var reader = await selCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"Failed to lock saga_inbox_entity_state row ({entityType}, {keyHash}).");
                }

                dbCompositeKey = reader.GetString(0);
                dbLastAppliedVersion = reader.GetInt64(1);
                _ = reader.GetString(2);
                dbIsQuarantined = reader.GetBoolean(3);
                dbRetryCount = reader.GetInt32(4);
            }

            // 1. 64-bit hash collision guard
            if (!string.Equals(dbCompositeKey, compositeKey, StringComparison.Ordinal))
            {
                _logger?.LogWarning(
                    "Inbox 64-bit key_hash collision detected for EntityType={EntityType}, KeyHash={KeyHash}: expected '{Expected}', got '{Incoming}'.",
                    entityType, keyHash, dbCompositeKey, compositeKey);

                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.ConflictRejected,
                    EErrorCode.ConcurrencyConflict,
                    DlqId: null,
                    CurrentAppliedVersion: dbLastAppliedVersion,
                    Reason: $"composite_key collision on key_hash {keyHash}");
            }

            // 2. Duplicate / already applied check
            if (envelope.PostVersion <= dbLastAppliedVersion)
            {
                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.DuplicateDropped,
                    ErrorCode: null,
                    DlqId: null,
                    CurrentAppliedVersion: dbLastAppliedVersion,
                    Reason: "Duplicate or already-applied event");
            }

            // 3. Quarantine gate (allow gap fill when filling missing versions prior to ReplayDeadLetterAsync)
            if (dbIsQuarantined)
            {
                if (allowQuarantinedGapFill && envelope.PreVersion == dbLastAppliedVersion)
                {
                    if (applyMutationInTxAsync != null)
                        await applyMutationInTxAsync(conn, tx, token).ConfigureAwait(false);

                    const string gapFillSql = """
                        UPDATE public.saga_inbox_entity_state
                        SET last_applied_version = @post_ver,
                            last_message_id = @msg_id,
                            updated_at = CURRENT_TIMESTAMP
                        WHERE entity_type = @entity_type AND key_hash = @key_hash;
                        """;

                    await using var gfCmd = new NpgsqlCommand(gapFillSql, conn, tx);
                    gfCmd.Parameters.Add(new NpgsqlParameter("post_ver", NpgsqlDbType.Bigint) { Value = envelope.PostVersion });
                    gfCmd.Parameters.Add(new NpgsqlParameter("msg_id", NpgsqlDbType.Varchar) { Value = messageId });
                    gfCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                    gfCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                    await gfCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                    return new SagaInboxProcessOutcome(
                        ESagaInboxProcessingResult.Applied,
                        ErrorCode: null,
                        DlqId: null,
                        CurrentAppliedVersion: envelope.PostVersion,
                        Reason: "Applied quarantined gap-fill transition");
                }

                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.DeadLetter,
                    EErrorCode.InboxCausalityGapDeadLetter,
                    DlqId: null,
                    CurrentAppliedVersion: dbLastAppliedVersion,
                    Reason: "Entity is quarantined in DLQ");
            }

            // 4. Consecutive causal transition (handles genesis 0 == 0 and v -> v+1)
            if (envelope.PreVersion == dbLastAppliedVersion)
            {
                if (applyMutationInTxAsync != null)
                    await applyMutationInTxAsync(conn, tx, token).ConfigureAwait(false);

                const string applySql = """
                    UPDATE public.saga_inbox_entity_state
                    SET last_applied_version = @post_ver,
                        last_message_id = @msg_id,
                        retry_count = 0,
                        updated_at = CURRENT_TIMESTAMP
                    WHERE entity_type = @entity_type AND key_hash = @key_hash;
                    """;

                await using var applyCmd = new NpgsqlCommand(applySql, conn, tx);
                applyCmd.Parameters.Add(new NpgsqlParameter("post_ver", NpgsqlDbType.Bigint) { Value = envelope.PostVersion });
                applyCmd.Parameters.Add(new NpgsqlParameter("msg_id", NpgsqlDbType.Varchar) { Value = messageId });
                applyCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                applyCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                await applyCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.Applied,
                    ErrorCode: null,
                    DlqId: null,
                    CurrentAppliedVersion: envelope.PostVersion,
                    Reason: null);
            }

            // 5. Causal gap (pre_version > last_applied_version): bounded retry -> DLQ quarantine
            if (envelope.PreVersion > dbLastAppliedVersion)
            {
                int nextRetry = dbRetryCount + 1;
                if (nextRetry < effectiveMaxRetries)
                {
                    const string deferSql = """
                        UPDATE public.saga_inbox_entity_state
                        SET retry_count = @retry_count,
                            updated_at = CURRENT_TIMESTAMP
                        WHERE entity_type = @entity_type AND key_hash = @key_hash;
                        """;

                    await using var deferCmd = new NpgsqlCommand(deferSql, conn, tx);
                    deferCmd.Parameters.Add(new NpgsqlParameter("retry_count", NpgsqlDbType.Integer) { Value = nextRetry });
                    deferCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                    deferCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                    await deferCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                    return new SagaInboxProcessOutcome(
                        ESagaInboxProcessingResult.DeferredOutOfOrder,
                        ErrorCode: null,
                        DlqId: null,
                        CurrentAppliedVersion: dbLastAppliedVersion,
                        Reason: $"Causal gap: expected pre_version={dbLastAppliedVersion}, got {envelope.PreVersion} (retry {nextRetry}/{effectiveMaxRetries})");
                }

                const string quarantineSql = """
                    UPDATE public.saga_inbox_entity_state
                    SET is_quarantined = TRUE,
                        retry_count = @retry_count,
                        updated_at = CURRENT_TIMESTAMP
                    WHERE entity_type = @entity_type AND key_hash = @key_hash;
                    """;

                await using (var qCmd = new NpgsqlCommand(quarantineSql, conn, tx))
                {
                    qCmd.Parameters.Add(new NpgsqlParameter("retry_count", NpgsqlDbType.Integer) { Value = nextRetry });
                    qCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                    qCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                    await qCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                const string dlqInsertSql = """
                    INSERT INTO public.saga_inbox_dead_letter (
                        message_id, entity_type, key_hash, composite_key,
                        pre_version, failed_version, payload_json,
                        exception_type, exception_message, error_code, retry_count, status
                    )
                    VALUES (
                        @msg_id, @entity_type, @key_hash, @composite_key,
                        @pre_ver, @failed_ver, CAST(@payload_json AS JSONB),
                        @ex_type, @ex_msg, @error_code, @retry_count, @status
                    )
                    RETURNING dlq_id;
                    """;

                long dlqId;
                await using (var dlqCmd = new NpgsqlCommand(dlqInsertSql, conn, tx))
                {
                    dlqCmd.Parameters.Add(new NpgsqlParameter("msg_id", NpgsqlDbType.Varchar) { Value = messageId });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("composite_key", NpgsqlDbType.Varchar) { Value = compositeKey });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("pre_ver", NpgsqlDbType.Bigint) { Value = envelope.PreVersion });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("failed_ver", NpgsqlDbType.Bigint) { Value = envelope.PostVersion });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("payload_json", NpgsqlDbType.Text) { Value = payloadJson });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("ex_type", NpgsqlDbType.Varchar) { Value = nameof(SagaConcurrencyConflictException) });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("ex_msg", NpgsqlDbType.Text)
                    {
                        Value = $"Inbox causality gap exhausted ({nextRetry}/{effectiveMaxRetries}): expected pre_version={dbLastAppliedVersion}, incoming pre_version={envelope.PreVersion}"
                    });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("error_code", NpgsqlDbType.Integer) { Value = (int)EErrorCode.InboxCausalityGapDeadLetter });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("retry_count", NpgsqlDbType.Integer) { Value = nextRetry });
                    dlqCmd.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Varchar) { Value = ESagaDeadLetterStatus.Unresolved.ToDbStatus() });

                    object? scalar = await dlqCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                    dlqId = Convert.ToInt64(scalar);
                }

                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.DeadLetter,
                    EErrorCode.InboxCausalityGapDeadLetter,
                    DlqId: dlqId,
                    CurrentAppliedVersion: dbLastAppliedVersion,
                    Reason: "Quarantined into saga_inbox_dead_letter after retry exhaustion");
            }

            // 6. Stale base branch (pre_version < last_applied_version && post_version > last_applied_version)
            return new SagaInboxProcessOutcome(
                ESagaInboxProcessingResult.ConflictRejected,
                EErrorCode.ConcurrencyConflict,
                DlqId: null,
                CurrentAppliedVersion: dbLastAppliedVersion,
                Reason: $"Stale base branch: pre_version={envelope.PreVersion} < last_applied_version={dbLastAppliedVersion}");
        }, ct).ConfigureAwait(false);
    }

    public Task<SagaInboxProcessOutcome> ReplayDeadLetterAsync(
        long dlqId,
        Func<string, CancellationToken, Task>? applyMutationAsync = null,
        CancellationToken ct = default)
    {
        Func<string, NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? adapter = applyMutationAsync == null
            ? null
            : (payload, _, _, token) => applyMutationAsync(payload, token);
        return ReplayDeadLetterAsync(dlqId, adapter, ct);
    }

    public async Task<SagaInboxProcessOutcome> ReplayDeadLetterAsync(
        long dlqId,
        Func<string, NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? applyMutationInTxAsync,
        CancellationToken ct = default)
    {
        if (_postgresFactory == null)
            throw new InvalidOperationException("IPostgresFactoryWrapper is required for PostgresSagaInboxStore.");

        return await _postgresFactory.ExecuteInTransactionAsync(async (conn, tx, token) =>
        {
            const string lockDlqSql = """
                SELECT message_id, entity_type, key_hash, composite_key, pre_version, failed_version,
                       payload_json::text, status
                FROM public.saga_inbox_dead_letter
                WHERE dlq_id = @dlq_id
                FOR UPDATE;
                """;

            string msgId, entityType, compositeKey, payloadJson, dlqStatus;
            long keyHash, preVer, failedVer;

            await using (var dlqCmd = new NpgsqlCommand(lockDlqSql, conn, tx))
            {
                dlqCmd.Parameters.Add(new NpgsqlParameter("dlq_id", NpgsqlDbType.Bigint) { Value = dlqId });
                await using var reader = await dlqCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    return new SagaInboxProcessOutcome(
                        ESagaInboxProcessingResult.ConflictRejected,
                        EErrorCode.NotFound,
                        dlqId,
                        0,
                        $"DLQ record {dlqId} not found");
                }

                msgId = reader.GetString(0);
                entityType = reader.GetString(1);
                keyHash = reader.GetInt64(2);
                compositeKey = reader.GetString(3);
                preVer = reader.GetInt64(4);
                failedVer = reader.GetInt64(5);
                payloadJson = reader.GetString(6);
                dlqStatus = reader.GetString(7);
            }

            if (!string.Equals(dlqStatus, ESagaDeadLetterStatus.Unresolved.ToDbStatus(), StringComparison.Ordinal))
            {
                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.DuplicateDropped,
                    ErrorCode: null,
                    dlqId,
                    failedVer,
                    $"DLQ record {dlqId} already in status '{dlqStatus}'");
            }

            const string lockStateSql = """
                SELECT composite_key, last_applied_version
                FROM public.saga_inbox_entity_state
                WHERE entity_type = @entity_type AND key_hash = @key_hash
                FOR UPDATE;
                """;

            string stateCompositeKey;
            long lastAppliedVer;

            await using (var stateCmd = new NpgsqlCommand(lockStateSql, conn, tx))
            {
                stateCmd.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                stateCmd.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                await using var reader = await stateCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    return new SagaInboxProcessOutcome(
                        ESagaInboxProcessingResult.ConflictRejected,
                        EErrorCode.NotFound,
                        dlqId,
                        0,
                        "Inbox entity state missing");
                }

                stateCompositeKey = reader.GetString(0);
                lastAppliedVer = reader.GetInt64(1);
            }

            if (!string.Equals(stateCompositeKey, compositeKey, StringComparison.Ordinal))
            {
                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.ConflictRejected,
                    EErrorCode.ConcurrencyConflict,
                    dlqId,
                    lastAppliedVer,
                    "composite_key mismatch during DLQ replay");
            }

            if (preVer != lastAppliedVer)
            {
                return new SagaInboxProcessOutcome(
                    ESagaInboxProcessingResult.DeferredOutOfOrder,
                    EErrorCode.InboxCausalityGapDeadLetter,
                    dlqId,
                    lastAppliedVer,
                    $"Cannot replay dlq_id={dlqId}: expected pre_version={lastAppliedVer}, got {preVer}");
            }

            if (applyMutationInTxAsync != null)
            {
                await applyMutationInTxAsync(payloadJson, conn, tx, token).ConfigureAwait(false);
            }

            const string updateStateSql = """
                UPDATE public.saga_inbox_entity_state
                SET last_applied_version = @post_ver,
                    last_message_id = @msg_id,
                    is_quarantined = FALSE,
                    retry_count = 0,
                    updated_at = CURRENT_TIMESTAMP
                WHERE entity_type = @entity_type AND key_hash = @key_hash;
                """;

            await using (var updState = new NpgsqlCommand(updateStateSql, conn, tx))
            {
                updState.Parameters.Add(new NpgsqlParameter("post_ver", NpgsqlDbType.Bigint) { Value = failedVer });
                updState.Parameters.Add(new NpgsqlParameter("msg_id", NpgsqlDbType.Varchar) { Value = msgId });
                updState.Parameters.Add(new NpgsqlParameter("entity_type", NpgsqlDbType.Varchar) { Value = entityType });
                updState.Parameters.Add(new NpgsqlParameter("key_hash", NpgsqlDbType.Bigint) { Value = keyHash });
                await updState.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            const string resolveDlqSql = """
                UPDATE public.saga_inbox_dead_letter
                SET status = @resolved_status,
                    resolved_at = CURRENT_TIMESTAMP
                WHERE dlq_id = @dlq_id;
                """;

            await using (var resDlq = new NpgsqlCommand(resolveDlqSql, conn, tx))
            {
                resDlq.Parameters.Add(new NpgsqlParameter("resolved_status", NpgsqlDbType.Varchar) { Value = ESagaDeadLetterStatus.Resolved.ToDbStatus() });
                resDlq.Parameters.Add(new NpgsqlParameter("dlq_id", NpgsqlDbType.Bigint) { Value = dlqId });
                await resDlq.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            return new SagaInboxProcessOutcome(
                ESagaInboxProcessingResult.Applied,
                ErrorCode: null,
                dlqId,
                failedVer,
                "DLQ replayed and entity un-quarantined");
        }, ct).ConfigureAwait(false);
    }
}
