using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// PostgreSQL implementation of <see cref="ISagaOutboxStore"/> using <c>FOR UPDATE SKIP LOCKED</c>
/// causal head-of-line claiming, stale claim recovery, and <c>PENDING_DLQ</c> drain transactions.
/// </summary>
public sealed class PostgresSagaOutboxStore : ISagaOutboxStore
{
    private readonly IPostgresFactoryWrapper? _postgresFactory;
    private readonly ILogger<PostgresSagaOutboxStore>? _logger;

    public PostgresSagaOutboxStore(
        IPostgresFactoryWrapper? postgresFactory = null,
        ILogger<PostgresSagaOutboxStore>? logger = null)
    {
        _postgresFactory = postgresFactory;
        _logger = logger;
    }

    public async Task<int> RecoverStaleClaimsAsync(int staleSeconds, CancellationToken cancellationToken = default)
    {
        if (_postgresFactory == null)
            return 0;

        cancellationToken.ThrowIfCancellationRequested();
        int effectiveStaleSeconds = Math.Max(1, staleSeconds);

        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_new,
                retry_count = retry_count + 1,
                error_code = @error_code_stale,
                last_error = COALESCE(last_error, 'Recovered stale PROCESSING claim'),
                updated_at = CURRENT_TIMESTAMP
            WHERE status = @status_processing
              AND updated_at < CURRENT_TIMESTAMP - make_interval(secs => @stale_seconds)
            RETURNING outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_processing", ESagaOutboxStatus.Processing.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code_stale", (int)EErrorCode.OutboxStaleClaimRecovered, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("stale_seconds", effectiveStaleSeconds, NpgsqlDbType.Integer)
        };

        var cmd = new NpOnDbCommand(EDb.Postgres, sql, parameters);
        var res = await _postgresFactory.ExecuteWithTransaction([cmd]).ConfigureAwait(false);
        if (res == null || !res.TryGetValue(cmd, out var wrapper))
            return 0;

        using (wrapper)
        {
            if (wrapper.Status && wrapper is INpOnTableWrapper table && table.RawData != null)
            {
                return table.RawData.Count;
            }
            return 0;
        }
    }

    public async Task<IReadOnlyList<SagaOutboxRecord>> ClaimPendingBatchAsync(
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        if (_postgresFactory == null)
            return [];

        cancellationToken.ThrowIfCancellationRequested();

        const string claimSql = """
            WITH claimed AS (
                SELECT o.outbox_id
                FROM public.saga_outbox o
                WHERE o.status IN (@status_new, @status_failed)
                  AND NOT EXISTS (
                      SELECT 1
                      FROM public.saga_outbox p
                      WHERE p.entity_type = o.entity_type
                        AND p.key_hash = o.key_hash
                        AND p.outbox_id < o.outbox_id
                        AND p.status IN (@status_new, @status_processing, @status_failed, @status_pending_dlq)
                  )
                ORDER BY o.outbox_id ASC
                LIMIT @batch_size
                FOR UPDATE OF o SKIP LOCKED
            )
            UPDATE public.saga_outbox o
            SET status = @status_processing,
                updated_at = CURRENT_TIMESTAMP
            FROM claimed
            WHERE o.outbox_id = claimed.outbox_id
            RETURNING
                o.outbox_id,
                o.saga_id,
                o.entity_type,
                o.key_hash,
                o.entity_key,
                o.pre_version,
                o.post_version,
                o.sequence_number,
                o.event_type,
                o.payload_json::text AS payload_json,
                o.status,
                o.retry_count,
                o.created_at;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_failed", ESagaOutboxStatus.Failed.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_processing", ESagaOutboxStatus.Processing.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_pending_dlq", ESagaOutboxStatus.PendingDlq.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("batch_size", Math.Max(1, batchSize), NpgsqlDbType.Integer)
        };

        var command = new NpOnDbCommand(EDb.Postgres, claimSql, parameters);
        var txResults = await _postgresFactory.ExecuteWithTransaction([command]).ConfigureAwait(false);
        if (txResults == null || !txResults.TryGetValue(command, out var result))
            return [];

        using (result)
        {
            return MaterializeOutboxRows(result);
        }
    }

    public async Task<IReadOnlyList<SagaOutboxRecord>> DrainPendingDlqAsync(
        int batchSize,
        Func<SagaOutboxRecord, CancellationToken, Task<bool>> dlqPublisher,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dlqPublisher);
        if (_postgresFactory == null)
            return [];

        const string selectSql = """
            SELECT o.outbox_id, o.saga_id, o.entity_type, o.key_hash, o.entity_key,
                   o.pre_version, o.post_version, o.sequence_number, o.event_type,
                   o.payload_json::text AS payload_json, o.status, o.retry_count, o.created_at
            FROM public.saga_outbox o
            WHERE o.status = @status_pending_dlq
            ORDER BY o.outbox_id ASC
            LIMIT @batch_size
            FOR UPDATE OF o SKIP LOCKED;
            """;

        const string updateSql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                processed_at = CURRENT_TIMESTAMP,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        return await _postgresFactory.ExecuteInTransactionAsync(async (conn, tx, ct) =>
        {
            var pendingDlqRows = new List<SagaOutboxRecord>();
            await using (var selectCmd = new NpgsqlCommand(selectSql, conn, tx))
            {
                selectCmd.Parameters.Add(new NpgsqlParameter("status_pending_dlq", NpgsqlDbType.Varchar)
                {
                    Value = ESagaOutboxStatus.PendingDlq.ToDbStatus()
                });
                selectCmd.Parameters.Add(new NpgsqlParameter("batch_size", NpgsqlDbType.Integer)
                {
                    Value = Math.Max(1, batchSize)
                });

                await using var reader = await selectCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    pendingDlqRows.Add(new SagaOutboxRecord
                    {
                        OutboxId = reader.GetInt64(0),
                        SagaId = reader.GetGuid(1),
                        EntityType = reader.IsDBNull(2) ? "unknown" : reader.GetString(2),
                        KeyHash = reader.GetInt64(3),
                        EntityKey = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                        PreVersion = reader.GetInt64(5),
                        PostVersion = reader.GetInt64(6),
                        SequenceNumber = reader.GetInt64(7),
                        EventType = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                        PayloadJson = reader.IsDBNull(9) ? "{}" : reader.GetString(9),
                        Status = reader.IsDBNull(10) ? ESagaOutboxStatus.PendingDlq.ToDbStatus() : reader.GetString(10),
                        RetryCount = reader.GetInt32(11),
                        CreatedAt = reader.IsDBNull(12) ? DateTime.UtcNow : reader.GetDateTime(12)
                    });
                }
            }

            var drained = new List<SagaOutboxRecord>();
            for (int i = 0; i < pendingDlqRows.Count; i++)
            {
                var record = pendingDlqRows[i];
                if (await dlqPublisher(record, ct).ConfigureAwait(false))
                {
                    await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
                    updateCmd.Parameters.Add(new NpgsqlParameter("next_status", NpgsqlDbType.Varchar)
                    {
                        Value = ESagaOutboxStatus.DeadLetter.ToDbStatus()
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("retry_count", NpgsqlDbType.Integer)
                    {
                        Value = record.RetryCount
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("error_code", NpgsqlDbType.Integer)
                    {
                        Value = (int)EErrorCode.OutboxRelayMaxRetriesExceeded
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("last_error", NpgsqlDbType.Text)
                    {
                        Value = TruncateError("Drained from PENDING_DLQ to RabbitMQ DLQ.")
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("outbox_id", NpgsqlDbType.Bigint)
                    {
                        Value = record.OutboxId
                    });
                    await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    drained.Add(record);
                }
            }

            return (IReadOnlyList<SagaOutboxRecord>)drained;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkPublishedAsync(long outboxId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_published,
                published_at = CURRENT_TIMESTAMP,
                processed_at = CURRENT_TIMESTAMP,
                error_code = NULL,
                last_error = NULL,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_published", ESagaOutboxStatus.Published.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    public async Task MarkTransientFailureAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.Failed.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.OutboxRelayTransientFailure, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    public async Task MarkPendingDlqAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.PendingDlq.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.BrokerUnavailable, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    public async Task MarkDeadLetterAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                processed_at = CURRENT_TIMESTAMP,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.DeadLetter.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.OutboxRelayMaxRetriesExceeded, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    public async Task ReleaseCausalFollowerAsync(long outboxId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_new,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task ExecuteUpdateCommandAsync(string sql, List<INpOnDbCommandParam> parameters)
    {
        if (_postgresFactory == null)
        {
            _logger?.LogDebug("PostgresSagaOutboxStore update skipped because IPostgresFactoryWrapper is null.");
            return;
        }

        var cmd = new NpOnDbCommand(EDb.Postgres, sql, parameters);
        var res = await _postgresFactory.ExecuteWithTransaction([cmd]).ConfigureAwait(false);
        if (res != null)
        {
            foreach (var r in res.Values)
                r?.Dispose();
        }
    }

    private static List<SagaOutboxRecord> MaterializeOutboxRows(INpOnWrapperResult result)
    {
        if (!result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rawRows)
            return [];

        var records = new List<SagaOutboxRecord>(rawRows.Count);
        foreach (var row in rawRows)
        {
            if (row.Length < 13)
                continue;

            records.Add(new SagaOutboxRecord
            {
                OutboxId = Convert.ToInt64(row[0]),
                SagaId = row[1] is Guid g ? g : Guid.Parse(row[1]!.ToString()!),
                EntityType = row[2]?.ToString() ?? "unknown",
                KeyHash = Convert.ToInt64(row[3]),
                EntityKey = row[4]?.ToString() ?? string.Empty,
                PreVersion = Convert.ToInt64(row[5]),
                PostVersion = Convert.ToInt64(row[6]),
                SequenceNumber = Convert.ToInt64(row[7]),
                EventType = row[8]?.ToString() ?? string.Empty,
                PayloadJson = row[9]?.ToString() ?? "{}",
                Status = row[10]?.ToString() ?? ESagaOutboxStatus.Processing.ToDbStatus(),
                RetryCount = Convert.ToInt32(row[11]),
                CreatedAt = row[12] is DateTime dt ? dt : DateTime.UtcNow
            });
        }

        return records;
    }

    private static string TruncateError(string? errorMessage) =>
        string.IsNullOrEmpty(errorMessage)
            ? string.Empty
            : (errorMessage.Length > 2000 ? errorMessage[..2000] : errorMessage);
}
