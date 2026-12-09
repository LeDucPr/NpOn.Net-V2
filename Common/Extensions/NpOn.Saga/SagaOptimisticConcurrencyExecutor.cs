using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Logging;
using NpgsqlTypes;

namespace Common.Extensions.NpOn.Saga;

public sealed record SagaOccGuardDescriptor(
    IBaseNpOnDbCommand Command,
    string EntityType,
    string TableName,
    string PrimaryKeyColumn,
    object PrimaryKeyValue,
    string EntityKey,
    long? ExpectedVersion = null,
    Guid? ExpectedVersionGuid = null,
    string VersionColumn = "version_id",
    int RowOrdinal = -1);

/// <summary>
/// Lock-free Optimistic Concurrency Control (OCC) and Transactional Outbox executor
/// built on <see cref="IPostgresFactoryWrapper"/> with 64-bit canonical advisory locking.
/// </summary>
public sealed class SagaOptimisticConcurrencyExecutor
{
    public const string DefaultConflictMessage = "Concurrent modification detected, please retry";
    internal const string OccConflictSentinel = "__NPON_SAGA_OCC_CONFLICT__";

    private static readonly int[] DefaultBackoffMs = [20, 60, 150];
    private const int DefaultJitterMaxMs = 15;

    private readonly ILogger<SagaOptimisticConcurrencyExecutor>? _logger;

    public SagaOptimisticConcurrencyExecutor(ILogger<SagaOptimisticConcurrencyExecutor>? logger = null)
    {
        _logger = logger;
    }

    private static CompiledSagaMetadata ResolveMeta<TDomain>() where TDomain : BaseDomain =>
        CompiledSagaMetadata.Resolve<TDomain>();

    private static string ResolveFieldColumn<TDomain>(Expression<Func<TDomain, object?>> fieldSelector)
        where TDomain : BaseDomain
    {
        ArgumentNullException.ThrowIfNull(fieldSelector);

        Expression body = fieldSelector.Body;
        if (body is UnaryExpression unary && unary.NodeType == ExpressionType.Convert)
            body = unary.Operand;

        if (body is not MemberExpression memberExpr)
        {
            throw new ArgumentException(
                $"Field selector must reference a direct property or field on '{typeof(TDomain).Name}'.",
                nameof(fieldSelector));
        }

        var meta = ResolveMeta<TDomain>();
        if (!meta.PropertyToFieldMap.TryGetValue(memberExpr.Member.Name, out string? column))
        {
            throw new InvalidOperationException(
                $"Member '{typeof(TDomain).Name}.{memberExpr.Member.Name}' is missing a [Field(\"...\")] attribute.");
        }

        return column;
    }

    /// <summary>
    /// Builds a transaction-scoped 64-bit PostgreSQL advisory lock command (<c>pg_advisory_xact_lock</c>)
    /// hashed via <see cref="SagaKeyHasher.Hash64(ReadOnlySpan{char})"/> (eliminating 32-bit <c>hashtext</c> collisions).
    /// </summary>
    public static IBaseNpOnDbCommand BuildAdvisoryLockCommand(string lockKey)
    {
        if (string.IsNullOrWhiteSpace(lockKey))
            throw new ArgumentException("Advisory lock key cannot be null or whitespace.", nameof(lockKey));

        long lockId = SagaKeyHasher.Hash64(lockKey.AsSpan());
        return new NpOnDbCommand(
            EDb.Postgres,
            "SELECT pg_advisory_xact_lock(@__saga_lock_id);",
            [
                new NpOnDbCommandParam<NpgsqlDbType>("__saga_lock_id", lockId, NpgsqlDbType.Bigint)
            ]);
    }

    public Task<long?> ReadVersionAsync<TDomain>(
        IPostgresFactoryWrapper repository,
        object pkValue) where TDomain : BaseDomain
    {
        var meta = ResolveMeta<TDomain>();
        if (!meta.HasVersionMember)
            return Task.FromResult<long?>(null);

        return ReadVersionAsync(repository, meta.QualifiedTableName, meta.PrimaryKeyColumn, pkValue, meta.VersionColumn);
    }

    public Task<Dictionary<Guid, long>> ReadVersionsAsync<TDomain>(
        IPostgresFactoryWrapper repository,
        IEnumerable<Guid> pkValues) where TDomain : BaseDomain
    {
        var meta = ResolveMeta<TDomain>();
        if (!meta.HasVersionMember)
            return Task.FromResult(new Dictionary<Guid, long>());

        return ReadVersionsAsync(repository, meta.QualifiedTableName, meta.PrimaryKeyColumn, pkValues, meta.VersionColumn);
    }

    public Task<Dictionary<Guid, Guid>> ReadUuidVersionsAsync<TDomain>(
        IPostgresFactoryWrapper repository,
        IEnumerable<Guid> pkValues) where TDomain : BaseDomain
    {
        var meta = ResolveMeta<TDomain>();
        if (!meta.HasVersionMember)
            return Task.FromResult(new Dictionary<Guid, Guid>());

        return ReadUuidVersionsAsync(repository, meta.QualifiedTableName, meta.PrimaryKeyColumn, pkValues, meta.VersionColumn);
    }

    public async Task<long?> ReadVersionAsync(
        IPostgresFactoryWrapper repository,
        string table,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id")
    {
        ArgumentNullException.ThrowIfNull(repository);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(table, nameof(table));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);

        string sql = $"SELECT {versionColumn} FROM {table} WHERE {pkColumn} = @__ver_pk LIMIT 1;";
        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam("__ver_pk", pkValue)
        };

        using var result = await repository.ExecuteAsync(sql, parameters).ConfigureAwait(false);
        if (result == null || !result.Status)
            return null;

        if (!TryExtractFirstScalar(result, versionColumn, out object? rawVal) || rawVal == null)
            return null;

        return Convert.ToInt64(rawVal);
    }

    public async Task<Dictionary<Guid, long>> ReadVersionsAsync(
        IPostgresFactoryWrapper repository,
        string table,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id")
    {
        ArgumentNullException.ThrowIfNull(repository);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(table, nameof(table));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        var map = new Dictionary<Guid, long>(distinctIds.Length);
        if (distinctIds.Length == 0)
            return map;

        string sql = $"SELECT {pkColumn}, {versionColumn} FROM {table} WHERE {pkColumn} = ANY(@__ver_pks);";
        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("__ver_pks", distinctIds, NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        };

        using var result = await repository.ExecuteAsync(sql, parameters).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper tableWrapper || tableWrapper.RawData is not { Count: > 0 } rawRows)
            return map;

        foreach (var row in rawRows)
        {
            if (row.Length < 2 || row[0] == null || row[0] == DBNull.Value || row[1] == null || row[1] == DBNull.Value)
                continue;

            Guid id = row[0] is Guid g ? g : Guid.Parse(row[0].ToString()!);
            long ver = Convert.ToInt64(row[1]);
            map[id] = ver;
        }

        return map;
    }

    public async Task<Dictionary<Guid, Guid>> ReadUuidVersionsAsync(
        IPostgresFactoryWrapper repository,
        string table,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id")
    {
        ArgumentNullException.ThrowIfNull(repository);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(table, nameof(table));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        var map = new Dictionary<Guid, Guid>(distinctIds.Length);
        if (distinctIds.Length == 0)
            return map;

        string sql = $"SELECT {pkColumn}, {versionColumn} FROM {table} WHERE {pkColumn} = ANY(@__ver_pks);";
        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("__ver_pks", distinctIds, NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        };

        using var result = await repository.ExecuteAsync(sql, parameters).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper tableWrapper || tableWrapper.RawData is not { Count: > 0 } rawRows)
            return map;

        foreach (var row in rawRows)
        {
            if (row.Length < 2 || row[0] == null || row[0] == DBNull.Value || row[1] == null || row[1] == DBNull.Value)
                continue;

            Guid id = row[0] is Guid g ? g : Guid.Parse(row[0].ToString()!);
            Guid ver = row[1] is Guid vg ? vg : Guid.Parse(row[1].ToString()!);
            map[id] = ver;
        }

        return map;
    }

    public static SagaOccGuardDescriptor BuildVersionBumpGuard<TDomain>(
        object pkValue,
        long expectedVersion,
        string? entityKey = null) where TDomain : BaseDomain
    {
        var meta = ResolveMeta<TDomain>();
        return BuildVersionBumpGuardByMeta(meta, pkValue, expectedVersion, entityKey);
    }

    internal static SagaOccGuardDescriptor BuildVersionBumpGuardByMeta(
        CompiledSagaMetadata meta,
        object pkValue,
        long expectedVersion,
        string? entityKey = null)
    {
        return BuildVersionBumpGuard(
            meta.TableName,
            meta.QualifiedTableName,
            meta.PrimaryKeyColumn,
            pkValue,
            expectedVersion,
            versionColumn: meta.VersionColumn,
            entityKey: entityKey);
    }

    public static SagaOccGuardDescriptor BuildVersionBumpGuard(
        string entityType,
        string table,
        string pkColumn,
        object pkValue,
        long expectedVersion,
        string? additionalWhereClause = null,
        IEnumerable<INpOnDbCommandParam>? extraParams = null,
        string? entityKey = null,
        string versionColumn = "version_id")
    {
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(table, nameof(table));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);

        string resolvedKey = string.IsNullOrWhiteSpace(entityKey) ? pkValue.ToString() ?? string.Empty : entityKey;

        var parameters = new List<INpOnDbCommandParam>();
        if (extraParams != null)
            parameters.AddRange(extraParams);

        parameters.Add(new NpOnDbCommandParam("__occ_pk", pkValue));
        parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__occ_expected_version", expectedVersion, NpgsqlDbType.Bigint));

        var sql = new StringBuilder(320);
        sql.Append("WITH updated AS (");
        sql.Append("UPDATE ").Append(table).Append(" SET ").Append(versionColumn).Append(" = ").Append(versionColumn).Append(" + 1 ");
        sql.Append("WHERE ").Append(pkColumn).Append(" = @__occ_pk AND ").Append(versionColumn).Append(" = @__occ_expected_version");
        if (!string.IsNullOrWhiteSpace(additionalWhereClause))
        {
            sql.Append(" AND (").Append(additionalWhereClause).Append(')');
        }
        sql.Append(" RETURNING ").Append(versionColumn).Append(") ");
        sql.Append("SELECT CASE WHEN EXISTS (SELECT 1 FROM updated) ");
        sql.Append("THEN (SELECT ").Append(versionColumn).Append(" FROM updated LIMIT 1) ");
        sql.Append("ELSE CAST(('").Append(OccConflictSentinel).Append("' || (SELECT COUNT(*) FROM updated)) AS BIGINT) END AS ").Append(versionColumn).Append(';');

        var cmd = new NpOnDbCommand(EDb.Postgres, sql.ToString(), parameters);
        return new SagaOccGuardDescriptor(
            cmd,
            entityType,
            table,
            pkColumn,
            pkValue,
            resolvedKey,
            ExpectedVersion: expectedVersion,
            VersionColumn: versionColumn);
    }

    public static SagaOccGuardDescriptor BuildUuidVersionedUpdateGuard<TDomain>(
        object pkValue,
        Guid expectedVersionUuid,
        IReadOnlyList<(Expression<Func<TDomain, object?>> Field, object? Value, NpgsqlDbType? DbType)> fieldUpdates,
        Guid? newVersionUuid = null,
        bool touchUpdatedAt = true,
        Expression<Func<TDomain, object?>>? nonNegativeCheckField = null,
        string? entityKey = null) where TDomain : BaseDomain
    {
        ArgumentNullException.ThrowIfNull(fieldUpdates);
        if (fieldUpdates.Count == 0)
            throw new ArgumentException("At least one field update is required.", nameof(fieldUpdates));

        var meta = ResolveMeta<TDomain>();
        var setParts = new List<string>(fieldUpdates.Count + 1);
        var extraParams = new List<INpOnDbCommandParam>(fieldUpdates.Count);

        for (int i = 0; i < fieldUpdates.Count; i++)
        {
            var (fieldExpr, value, dbType) = fieldUpdates[i];
            string col = ResolveFieldColumn(fieldExpr);
            string paramName = $"__occ_f{i}";
            setParts.Add($"{col} = @{paramName}");

            object paramVal = value ?? DBNull.Value;
            if (dbType.HasValue)
                extraParams.Add(new NpOnDbCommandParam<NpgsqlDbType>(paramName, paramVal, dbType.Value));
            else
                extraParams.Add(new NpOnDbCommandParam(paramName, paramVal));
        }

        if (touchUpdatedAt)
        {
            setParts.Add("updated_at = CURRENT_TIMESTAMP");
        }

        string? additionalWhere = null;
        if (nonNegativeCheckField != null)
        {
            string checkCol = ResolveFieldColumn(nonNegativeCheckField);
            additionalWhere = $"{checkCol} >= 0";
        }

        return BuildUuidVersionedUpdateGuard(
            entityType: meta.TableName,
            table: meta.QualifiedTableName,
            pkColumn: meta.PrimaryKeyColumn,
            pkValue: pkValue,
            expectedVersionUuid: expectedVersionUuid,
            setClause: string.Join(", ", setParts),
            newVersionUuid: newVersionUuid,
            extraParams: extraParams,
            additionalWhereClause: additionalWhere,
            entityKey: entityKey,
            versionColumn: meta.VersionColumn);
    }

    public static SagaOccGuardDescriptor BuildUuidVersionedUpdateGuard(
        string entityType,
        string table,
        string pkColumn,
        object pkValue,
        Guid expectedVersionUuid,
        string setClause,
        Guid? newVersionUuid = null,
        IEnumerable<INpOnDbCommandParam>? extraParams = null,
        string? additionalWhereClause = null,
        string? entityKey = null,
        string versionColumn = "version_id")
    {
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(table, nameof(table));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);

        if (string.IsNullOrWhiteSpace(setClause))
            throw new ArgumentException("SET clause cannot be null or empty.", nameof(setClause));

        Guid targetNewVersion = newVersionUuid.HasValue && newVersionUuid.Value != Guid.Empty
            ? newVersionUuid.Value
            : IndexerMode.CreateGuid();
        string resolvedKey = string.IsNullOrWhiteSpace(entityKey) ? pkValue.ToString() ?? string.Empty : entityKey;

        var parameters = new List<INpOnDbCommandParam>();
        if (extraParams != null)
            parameters.AddRange(extraParams);

        parameters.Add(new NpOnDbCommandParam("__occ_pk", pkValue));
        parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__occ_expected_version_id", expectedVersionUuid, NpgsqlDbType.Uuid));
        parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__occ_new_version_id", targetNewVersion, NpgsqlDbType.Uuid));

        var sql = new StringBuilder(384);
        sql.Append("WITH updated AS (");
        sql.Append("UPDATE ").Append(table).Append(' ');
        sql.Append("SET ").Append(setClause).Append(", ").Append(versionColumn).Append(" = @__occ_new_version_id ");
        sql.Append("WHERE ").Append(pkColumn).Append(" = @__occ_pk AND ").Append(versionColumn).Append(" = @__occ_expected_version_id");
        if (!string.IsNullOrWhiteSpace(additionalWhereClause))
        {
            sql.Append(" AND (").Append(additionalWhereClause).Append(')');
        }
        sql.Append(" RETURNING ").Append(versionColumn).Append(") ");
        sql.Append("SELECT CASE WHEN EXISTS (SELECT 1 FROM updated) ");
        sql.Append("THEN (SELECT ").Append(versionColumn).Append(" FROM updated LIMIT 1) ");
        sql.Append("ELSE CAST(('").Append(OccConflictSentinel).Append("' || (SELECT COUNT(*) FROM updated)) AS UUID) END AS ").Append(versionColumn).Append(';');

        var cmd = new NpOnDbCommand(EDb.Postgres, sql.ToString(), parameters);
        return new SagaOccGuardDescriptor(
            cmd,
            entityType,
            table,
            pkColumn,
            pkValue,
            resolvedKey,
            ExpectedVersionGuid: expectedVersionUuid,
            VersionColumn: versionColumn);
    }

    public static IBaseNpOnDbCommand BuildOutboxInsertCommand(
        SagaOutboxEvent outboxEvent,
        long preVersion,
        long postVersion)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);

        Guid sagaId = outboxEvent.SagaId == Guid.Empty ? IndexerMode.CreateSagaId() : outboxEvent.SagaId;
        string entityKey = outboxEvent.EntityKey ?? string.Empty;
        long keyHash = SagaKeyHasher.Hash64(entityKey.AsSpan());
        long sequenceNumber = outboxEvent.SequenceNumber ?? (postVersion > 0 ? postVersion : 1L);
        string payloadJson = string.IsNullOrWhiteSpace(outboxEvent.PayloadJson) ? "{}" : outboxEvent.PayloadJson;

        const string sql = """
            INSERT INTO public.saga_outbox (
                saga_id, entity_type, key_hash, entity_key,
                pre_version, post_version, sequence_number,
                event_type, payload_json, status
            )
            VALUES (
                @__outbox_saga_id, @__outbox_entity_type, @__outbox_key_hash, @__outbox_entity_key,
                @__outbox_pre_version, @__outbox_post_version, @__outbox_sequence_number,
                @__outbox_event_type, CAST(@__outbox_payload_json AS JSONB), @__outbox_status
            );
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_saga_id", sagaId, NpgsqlDbType.Uuid),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_type", string.IsNullOrWhiteSpace(outboxEvent.EntityType) ? "unknown" : outboxEvent.EntityType, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_key_hash", keyHash, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_key", entityKey, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_pre_version", preVersion, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_post_version", postVersion, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_sequence_number", sequenceNumber, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_type", outboxEvent.EventType, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_payload_json", payloadJson, NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_status", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar)
        };

        return new NpOnDbCommand(EDb.Postgres, sql, parameters);
    }

    public async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteTransactionWithOccGuardsAsync(
        IPostgresFactoryWrapper repository,
        IReadOnlyList<IBaseNpOnDbCommand> commands,
        IReadOnlyList<SagaOccGuardDescriptor> occGuards,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(occGuards);

        cancellationToken.ThrowIfCancellationRequested();

        var results = await repository.ExecuteWithTransaction(commands).ConfigureAwait(false);
        if (results == null)
        {
            throw new InvalidOperationException("PostgreSQL transaction returned null result dictionary.");
        }

        var guardByCommand = new Dictionary<IBaseNpOnDbCommand, List<SagaOccGuardDescriptor>>(occGuards.Count);
        foreach (var guard in occGuards)
        {
            if (!guardByCommand.TryGetValue(guard.Command, out var guardList))
            {
                guardList = [];
                guardByCommand[guard.Command] = guardList;
            }
            guardList.Add(guard);
        }

        foreach (var kvp in results)
        {
            if (kvp.Value.Status)
                continue;

            string? errDetail = (kvp.Value as NpOnWrapperResult)?.ErrorMessage
                ?? (kvp.Value as NpOnWrapperResult)?.LastException?.Message;
            bool isSentinelError = errDetail != null &&
                errDetail.Contains(OccConflictSentinel, StringComparison.Ordinal);

            if (guardByCommand.TryGetValue(kvp.Key, out var commandGuards) && commandGuards.Count > 0)
            {
                int? sentinelOrdinal = isSentinelError ? TryParseOccConflictOrdinal(errDetail) : null;
                SagaOccGuardDescriptor? sentinelCandidate = null;
                if (sentinelOrdinal.HasValue)
                {
                    sentinelCandidate = commandGuards.FirstOrDefault(g => g.RowOrdinal == sentinelOrdinal.Value);
                    if (sentinelCandidate == null && sentinelOrdinal.Value >= 0 && sentinelOrdinal.Value < commandGuards.Count)
                    {
                        sentinelCandidate = commandGuards[sentinelOrdinal.Value];
                    }
                }

                SagaOccGuardDescriptor? matchedGuard = null;
                long? matchedActualLong = null;
                long? sentinelProbedActualLong = null;
                bool anyVersionMismatch = false;

                if (sentinelCandidate != null)
                {
                    var (isMismatch, actualLong, _) = await ProbeActualVersionAsync(repository, sentinelCandidate).ConfigureAwait(false);
                    sentinelProbedActualLong = actualLong;
                    if (isMismatch)
                    {
                        matchedGuard = sentinelCandidate;
                        matchedActualLong = actualLong;
                        anyVersionMismatch = true;
                    }
                }

                if (!anyVersionMismatch)
                {
                    for (int i = 0; i < commandGuards.Count; i++)
                    {
                        var candidate = commandGuards[i];
                        if (ReferenceEquals(candidate, sentinelCandidate))
                            continue;

                        var (isMismatch, actualLong, _) = await ProbeActualVersionAsync(repository, candidate).ConfigureAwait(false);
                        if (isMismatch)
                        {
                            matchedGuard = candidate;
                            matchedActualLong = actualLong;
                            anyVersionMismatch = true;
                            break;
                        }
                    }
                }

                SagaOccGuardDescriptor failedGuard = matchedGuard ?? sentinelCandidate ?? commandGuards[0];
                long? reportedActualLong = matchedActualLong ?? sentinelProbedActualLong;

                DisposeResults(results);

                if (anyVersionMismatch || isSentinelError)
                {
                    if (failedGuard.ExpectedVersionGuid.HasValue)
                    {
                        throw new SagaConcurrencyConflictException(
                            failedGuard.EntityType,
                            failedGuard.EntityKey,
                            failedGuard.ExpectedVersionGuid.Value);
                    }

                    throw new SagaConcurrencyConflictException(
                        failedGuard.EntityType,
                        failedGuard.EntityKey,
                        failedGuard.ExpectedVersion ?? 0L,
                        reportedActualLong);
                }

                throw new InvalidOperationException(
                    $"Transactional OCC guard on '{failedGuard.TableName}' for key '{failedGuard.EntityKey}' failed: {errDetail ?? "unknown database error"}");
            }

            DisposeResults(results);
            throw new InvalidOperationException(
                $"PostgreSQL transaction rolled back due to a failed statement: {errDetail ?? "unknown database error"}");
        }

        return results;
    }

    public async Task<T> ExecuteWithOccRetryAsync<T>(
        Func<Task<T>> operation,
        int maxRetries = 3,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (maxRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRetries), "maxRetries must be non-negative.");

        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await operation().ConfigureAwait(false);
            }
            catch (SagaAdapterConflictException adapterEx)
            {
                var mapped = adapterEx.ExpectedVersionUuid.HasValue
                    ? new SagaConcurrencyConflictException(adapterEx.EntityTypeName, adapterEx.EntityKey, adapterEx.ExpectedVersionUuid.Value)
                    : new SagaConcurrencyConflictException(adapterEx.EntityTypeName, adapterEx.EntityKey, adapterEx.ExpectedVersion, adapterEx.ActualVersion);

                if (attempt >= maxRetries)
                    throw mapped;

                int baseDelayMs = DefaultBackoffMs[Math.Min(attempt, DefaultBackoffMs.Length - 1)];
                int jitterMs = Random.Shared.Next(0, DefaultJitterMaxMs + 1);
                int totalDelayMs = baseDelayMs + jitterMs;

                _logger?.LogWarning(
                    mapped,
                    "OCC adapter conflict on attempt {Attempt}/{MaxRetries} for {EntityType} '{EntityKey}'. Retrying in {DelayMs}ms.",
                    attempt + 1, maxRetries, mapped.EntityTypeName, mapped.EntityKey, totalDelayMs);

                await Task.Delay(totalDelayMs, cancellationToken).ConfigureAwait(false);
            }
            catch (SagaConcurrencyConflictException ex) when (attempt < maxRetries)
            {
                int baseDelayMs = DefaultBackoffMs[Math.Min(attempt, DefaultBackoffMs.Length - 1)];
                int jitterMs = Random.Shared.Next(0, DefaultJitterMaxMs + 1);
                int totalDelayMs = baseDelayMs + jitterMs;

                _logger?.LogWarning(
                    ex,
                    "OCC conflict on attempt {Attempt}/{MaxRetries} for {EntityType} '{EntityKey}'. Retrying in {DelayMs}ms.",
                    attempt + 1, maxRetries, ex.EntityTypeName, ex.EntityKey, totalDelayMs);

                await Task.Delay(totalDelayMs, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task ExecuteWithOccRetryAsync(
        Func<Task> operation,
        int maxRetries = 3,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await ExecuteWithOccRetryAsync(async () =>
        {
            await operation().ConfigureAwait(false);
            return true;
        }, maxRetries, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ExecuteWithOccRetryForResponseAsync(
        CommonResponse response,
        Func<Task> operation,
        int maxRetries = 3,
        string? conflictMessage = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(operation);

        try
        {
            await ExecuteWithOccRetryAsync(operation, maxRetries, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SagaAdapterConflictException adapterEx)
        {
            _logger?.LogWarning(
                adapterEx,
                "OCC retry budget exhausted ({MaxRetries} retries) for {EntityType} '{EntityKey}'. Returning clean conflict response.",
                maxRetries, adapterEx.EntityTypeName, adapterEx.EntityKey);

            response.SetFail(
                string.IsNullOrWhiteSpace(conflictMessage) ? DefaultConflictMessage : conflictMessage,
                EErrorCode.ConcurrencyConflict);
            return false;
        }
        catch (SagaConcurrencyConflictException ex)
        {
            _logger?.LogWarning(
                ex,
                "OCC retry budget exhausted ({MaxRetries} retries) for {EntityType} '{EntityKey}'. Returning clean conflict response.",
                maxRetries, ex.EntityTypeName, ex.EntityKey);

            response.SetFail(
                string.IsNullOrWhiteSpace(conflictMessage) ? DefaultConflictMessage : conflictMessage,
                EErrorCode.ConcurrencyConflict);
            return false;
        }
    }

    public static bool TryEnqueueAudit(SagaAuditChannel? auditChannel, SagaEntityAudit audit)
    {
        if (auditChannel == null || audit == null || audit.IsNoOp)
            return false;

        return auditChannel.TryWrite(new SagaAuditBatch([audit]));
    }

    internal static async Task<(bool Mismatch, long? ActualLong, Guid? ActualGuid)> ProbeActualVersionAsync(
        IPostgresFactoryWrapper repository,
        SagaOccGuardDescriptor guard)
    {
        try
        {
            string probeSql = $"SELECT {guard.VersionColumn} FROM {guard.TableName} WHERE {guard.PrimaryKeyColumn} = @__probe_pk LIMIT 1;";
            var probeParams = new List<INpOnDbCommandParam>
            {
                new NpOnDbCommandParam("__probe_pk", guard.PrimaryKeyValue)
            };

            using var probeResult = await repository.ExecuteAsync(probeSql, probeParams).ConfigureAwait(false);
            if (probeResult == null || !probeResult.Status)
                return (false, null, null);

            if (!TryExtractFirstScalar(probeResult, guard.VersionColumn, out object? actualRaw) || actualRaw == null)
                return (false, null, null);

            if (guard.ExpectedVersionGuid.HasValue)
            {
                Guid actualGuid = actualRaw is Guid g ? g : Guid.Parse(actualRaw.ToString()!);
                return (actualGuid != guard.ExpectedVersionGuid.Value, null, actualGuid);
            }

            if (guard.ExpectedVersion.HasValue)
            {
                long actualLong = Convert.ToInt64(actualRaw);
                return (actualLong != guard.ExpectedVersion.Value, actualLong, null);
            }

            return (true, null, null);
        }
        catch
        {
            return (true, null, null);
        }
    }

    internal static bool TryExtractFirstScalar(INpOnWrapperResult result, string columnName, out object? value)
    {
        value = null;
        if (result is not INpOnTableWrapper table)
            return false;

        if (table.RawData is { Count: > 0 } rawRows)
        {
            int colIdx = 0;
            if (table.NameToIndexMap != null && table.NameToIndexMap.TryGetValue(columnName, out int mappedIdx))
            {
                colIdx = mappedIdx;
            }

            if (rawRows[0].Length > colIdx)
            {
                object? cellVal = rawRows[0][colIdx];
                if (cellVal != null && cellVal != DBNull.Value)
                {
                    value = cellVal;
                    return true;
                }
            }
            return false;
        }

        if (table.RowWrappers is { Count: > 0 } rows && rows.TryGetValue(0, out var firstRow) && firstRow != null)
        {
            var dict = firstRow.GetRowWrapper();
            if (dict.TryGetValue(columnName, out var cell) && cell != null &&
                cell.ValueAsObject != null && cell.ValueAsObject != DBNull.Value)
            {
                value = cell.ValueAsObject;
                return true;
            }
        }

        return false;
    }

    private static int? TryParseOccConflictOrdinal(string? errDetail)
    {
        if (string.IsNullOrEmpty(errDetail))
            return null;

        int idx = errDetail.IndexOf(OccConflictSentinel, StringComparison.Ordinal);
        if (idx < 0)
            return null;

        int start = idx + OccConflictSentinel.Length;
        int end = start;
        while (end < errDetail.Length && char.IsDigit(errDetail[end]))
        {
            end++;
        }

        if (end > start && int.TryParse(errDetail.AsSpan(start, end - start), out int ordinal))
        {
            return ordinal;
        }

        return null;
    }

    private static void DisposeResults(Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult> results)
    {
        foreach (var res in results.Values)
        {
            res?.Dispose();
        }
    }
}
