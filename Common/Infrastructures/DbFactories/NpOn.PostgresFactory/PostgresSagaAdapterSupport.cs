using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.PostgresExtCm.Results;
using Npgsql;
using NpgsqlTypes;

namespace Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

/// <summary>
/// Shared PG-wire Saga/OCC/MERGE execution helpers used by both <see cref="PostgresFactoryWrapper"/>
/// and <c>YugaByteFactoryWrapper</c>.
/// </summary>
public static class PostgresSagaAdapterSupport
{
    public const string OccConflictSentinel = "__NPON_SAGA_OCC_CONFLICT__";

    public static async Task<long?> ReadVersionAsync(
        IDbFactoryWrapper repository,
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(qualifiedTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);
        cancellationToken.ThrowIfCancellationRequested();

        string sql = $"SELECT \"{versionColumn}\" FROM {qualifiedTable} WHERE \"{pkColumn}\" = @__ver_pk LIMIT 1;";
        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam("__ver_pk", pkValue)
        };

        using var result = await repository.ExecuteAsync(sql, parameters).ConfigureAwait(false);
        if (result == null || !result.Status)
            return null;

        if (!TryExtractFirstScalar(result, versionColumn, out object? rawVal) || rawVal == null)
            return null;

        return Convert.ToInt64(rawVal, CultureInfo.InvariantCulture);
    }

    public static async Task<Dictionary<Guid, long>> ReadVersionsAsync(
        IDbFactoryWrapper repository,
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(qualifiedTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);
        cancellationToken.ThrowIfCancellationRequested();

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        var map = new Dictionary<Guid, long>(distinctIds.Length);
        if (distinctIds.Length == 0)
            return map;

        string sql = $"SELECT \"{pkColumn}\", \"{versionColumn}\" FROM {qualifiedTable} WHERE \"{pkColumn}\" = ANY(@__ver_pks);";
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

            Guid id = row[0] is Guid g ? g : Guid.Parse(row[0]!.ToString()!);
            long ver = Convert.ToInt64(row[1], CultureInfo.InvariantCulture);
            map[id] = ver;
        }

        return map;
    }

    public static IBaseNpOnDbCommand BuildLockCommand(EDb engine, string lockKey)
    {
        if (string.IsNullOrWhiteSpace(lockKey))
            throw new ArgumentException("Advisory lock key cannot be null or whitespace.", nameof(lockKey));

        long lockId = SagaAdapterHelpers.Hash64(lockKey.AsSpan());
        return new NpOnDbCommand(
            engine,
            "SELECT pg_advisory_xact_lock(@__saga_lock_id);",
            [new NpOnDbCommandParam<NpgsqlDbType>("__saga_lock_id", lockId, NpgsqlDbType.Bigint)]);
    }

    public static IBaseNpOnDbCommand BuildOutboxInsertCommand(EDb engine, SagaOutboxExplicitItem item)
    {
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

        string payloadJson = string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson;
        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_saga_id", item.SagaId == Guid.Empty ? Guid.CreateVersion7() : item.SagaId, NpgsqlDbType.Uuid),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_type", string.IsNullOrWhiteSpace(item.EntityType) ? "unknown" : item.EntityType, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_key_hash", item.KeyHash, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_key", item.EntityKey ?? string.Empty, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_pre_version", item.PreVersion, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_post_version", item.PostVersion, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_sequence_number", item.SequenceNumber, NpgsqlDbType.Bigint),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_type", item.EventType, NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_payload_json", payloadJson, NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("__outbox_status", "NEW", NpgsqlDbType.Varchar)
        };

        return new NpOnDbCommand(engine, sql, parameters);
    }

    public static async Task<int> ExecuteOutboxOnlyAsync(
        IDbFactoryWrapper repository,
        EDb engine,
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(outboxItems);
        if (outboxItems.Count == 0)
            return 0;

        var commands = new List<IBaseNpOnDbCommand>((lockKeys?.Count ?? 0) + outboxItems.Count);
        if (lockKeys != null)
        {
            foreach (var key in lockKeys
                         .Where(k => !string.IsNullOrWhiteSpace(k))
                         .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                         .ThenBy(k => k, StringComparer.Ordinal))
            {
                commands.Add(BuildLockCommand(engine, key));
            }
        }

        for (int i = 0; i < outboxItems.Count; i++)
        {
            commands.Add(BuildOutboxInsertCommand(engine, outboxItems[i]));
        }

        var results = await repository.ExecuteWithTransaction(commands).ConfigureAwait(false);
        if (results == null)
            throw new InvalidOperationException($"{engine} outbox transaction returned null result dictionary.");

        try
        {
            foreach (var kvp in results)
            {
                if (!kvp.Value.Status)
                {
                    if (IsSerializationConflict(kvp.Value.LastException))
                    {
                        var first = outboxItems[0];
                        throw new SagaAdapterConflictException(
                            first.EntityType,
                            first.EntityKey,
                            first.PreVersion,
                            innerException: kvp.Value.LastException);
                    }

                    throw kvp.Value.LastException ?? new InvalidOperationException(
                        kvp.Value.ErrorMessage ?? $"{engine} outbox transaction failed.");
                }
            }
            return outboxItems.Count;
        }
        finally
        {
            foreach (var res in results.Values)
                res?.Dispose();
        }
    }

    public static async Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        IDbFactoryWrapper repository,
        EDb engine,
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Entities.Count == 0 && request.ExplicitOutboxItems.Count == 0)
            return new SagaMergeBatchResult();

        if (request.Entities.Count == 0)
        {
            int outboxOnly = await ExecuteOutboxOnlyAsync(
                repository, engine, request.ExplicitOutboxItems, request.LockKeys, cancellationToken).ConfigureAwait(false);
            return new SagaMergeBatchResult { OutboxInsertedCount = outboxOnly };
        }

        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(request.QualifiedTableName, nameof(request.QualifiedTableName));
        SqlIdentifierValidator.EnsureValidIdentifier(request.PrimaryKeyColumn, nameof(request.PrimaryKeyColumn));
        if (!string.IsNullOrWhiteSpace(request.VersionColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(request.VersionColumn, nameof(request.VersionColumn));

        var commands = new List<IBaseNpOnDbCommand>();
        foreach (string key in request.LockKeys
                     .Where(k => !string.IsNullOrWhiteSpace(k))
                     .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                     .ThenBy(k => k, StringComparer.Ordinal))
        {
            commands.Add(BuildLockCommand(engine, key));
        }

        bool emitCteOutbox = request.EmitOutbox && request.ExplicitOutboxItems.Count == 0;
        var (mergeCmd, projectedCols) = BuildMergeReturningCommand(engine, request, emitCteOutbox);
        commands.Add(mergeCmd);

        int explicitOutboxCount = 0;
        if (request.EmitOutbox && request.ExplicitOutboxItems.Count > 0)
        {
            foreach (var item in request.ExplicitOutboxItems)
            {
                commands.Add(BuildOutboxInsertCommand(engine, item));
                explicitOutboxCount++;
            }
        }

        Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>? results;
        try
        {
            results = await repository.ExecuteWithTransaction(commands).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsSerializationConflict(ex))
        {
            var first = request.Entities[0];
            throw new SagaAdapterConflictException(
                request.TableName,
                first.EntityKey,
                first.ExpectedVersion ?? 0L,
                innerException: ex);
        }

        if (results == null || !results.TryGetValue(mergeCmd, out var mergeWrapper))
            throw new InvalidOperationException($"{engine} MERGE returning CTE returned no result for '{request.TableName}'.");

        try
        {
            foreach (var kvp in results)
            {
                if (kvp.Value.Status)
                    continue;

                if (IsSerializationConflict(kvp.Value.LastException))
                {
                    var first = request.Entities[0];
                    throw new SagaAdapterConflictException(
                        request.TableName,
                        first.EntityKey,
                        first.ExpectedVersion ?? 0L,
                        innerException: kvp.Value.LastException);
                }

                string? errDetail = kvp.Value.ErrorMessage ?? kvp.Value.LastException?.Message;
                bool isSentinelError = errDetail != null && errDetail.Contains(OccConflictSentinel, StringComparison.Ordinal);
                if (kvp.Key == mergeCmd || isSentinelError)
                {
                    int? sentinelOrdinal = isSentinelError ? TryParseOccConflictOrdinal(errDetail) : null;
                    await ThrowIfOccMismatchAsync(repository, request, isSentinelError, sentinelOrdinal).ConfigureAwait(false);
                }

                throw kvp.Value.LastException ?? new InvalidOperationException(
                    $"{engine} transaction rolled back: {errDetail ?? "unknown database error"}");
            }

            return MaterializeBatchResult(request, projectedCols, mergeWrapper, emitCteOutbox, explicitOutboxCount);
        }
        finally
        {
            foreach (var res in results.Values)
                res?.Dispose();
        }
    }

    public static bool IsSerializationConflict(Exception? ex)
    {
        while (ex != null)
        {
            if (ex is PostgresException pgEx &&
                (string.Equals(pgEx.SqlState, "40001", StringComparison.Ordinal) ||
                 string.Equals(pgEx.SqlState, "40P01", StringComparison.Ordinal)))
            {
                return true;
            }
            ex = ex.InnerException;
        }
        return false;
    }

    private static (IBaseNpOnDbCommand Command, List<int> ProjectedColIndices) BuildMergeReturningCommand(
        EDb engine,
        SagaMergeExecutionRequest request,
        bool emitCteOutbox)
    {
        int rowCount = request.Entities.Count;
        int allColCount = request.Columns.Count;
        bool hasNumericVersion = request.HasNumericVersion;
        bool hasAnyExpectedVersion = request.Entities.Any(e => e.ExpectedVersion.HasValue);
        bool hasAnyNullExpectedVersion = hasAnyExpectedVersion && request.Entities.Any(e => !e.ExpectedVersion.HasValue);
        bool occEnabled = request.UseOcc && hasNumericVersion && hasAnyExpectedVersion;

        var activeIndices = new List<int>(allColCount);
        for (int c = 0; c < allColCount; c++)
        {
            var col = request.Columns[c];
            if (col.IsPrimaryKey || col.IsVersion || request.IsUseDefaultWhenNull ||
                col.MergeRule == ESagaMergeRule.PreserveExistingWhenNull)
            {
                activeIndices.Add(c);
                continue;
            }

            bool anyValue = false;
            for (int r = 0; r < rowCount; r++)
            {
                if (request.Entities[r].ColumnValues[c] != null)
                {
                    anyValue = true;
                    break;
                }
            }
            if (anyValue)
                activeIndices.Add(c);
        }

        var projectedIndices = new List<int>(allColCount);
        for (int c = 0; c < allColCount; c++)
        {
            if (!request.Columns[c].IsIgnored)
                projectedIndices.Add(c);
        }

        var parameters = new List<INpOnDbCommandParam>(rowCount * (activeIndices.Count + 4));
        var sql = new StringBuilder(1024 + rowCount * 128);
        string pkCol = $"\"{request.PrimaryKeyColumn}\"";
        string verCol = hasNumericVersion ? $"\"{request.VersionColumn}\"" : string.Empty;

        sql.Append("WITH anchor (__ord");
        foreach (int colIdx in activeIndices)
        {
            sql.Append(", \"").Append(request.Columns[colIdx].ColumnName).Append('"');
        }
        sql.Append(", __expected_ver, __saga_id, __entity_key, __key_hash) AS (VALUES ");

        for (int r = 0; r < rowCount; r++)
        {
            if (r > 0) sql.Append(", ");
            var entity = request.Entities[r];

            string ordParam = $"__m_ord_{r}";
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(ordParam, r, NpgsqlDbType.Integer));
            sql.Append("(@").Append(ordParam);

            for (int i = 0; i < activeIndices.Count; i++)
            {
                int colIdx = activeIndices[i];
                var colSpec = request.Columns[colIdx];
                var (normVal, normType) = NormalizeParameter(entity.ColumnValues[colIdx], colSpec.MemberType);
                string pName = $"__m_r{r}_c{i}";
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(pName, normVal, normType));

                if (r == 0)
                    sql.Append(", CAST(@").Append(pName).Append(" AS ").Append(GetExplicitPostgresCast(normType)).Append(')');
                else
                    sql.Append(", @").Append(pName);
            }

            string expParam = $"__m_exp_{r}";
            string sagaParam = $"__m_saga_{r}";
            string keyParam = $"__m_key_{r}";
            string hashParam = $"__m_hash_{r}";

            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(
                expParam, entity.ExpectedVersion.HasValue ? entity.ExpectedVersion.Value : DBNull.Value, NpgsqlDbType.Bigint));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(sagaParam, entity.SagaId, NpgsqlDbType.Uuid));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(keyParam, entity.EntityKey, NpgsqlDbType.Varchar));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(hashParam, entity.KeyHash, NpgsqlDbType.Bigint));

            if (r == 0)
            {
                sql.Append(", CAST(@").Append(expParam).Append(" AS BIGINT)");
                sql.Append(", CAST(@").Append(sagaParam).Append(" AS UUID)");
                sql.Append(", CAST(@").Append(keyParam).Append(" AS VARCHAR(128))");
                sql.Append(", CAST(@").Append(hashParam).Append(" AS BIGINT))");
            }
            else
            {
                sql.Append(", @").Append(expParam);
                sql.Append(", @").Append(sagaParam);
                sql.Append(", @").Append(keyParam);
                sql.Append(", @").Append(hashParam).Append(')');
            }
        }

        sql.Append("), ");
        if (occEnabled)
        {
            var lockedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                request.PrimaryKeyColumn,
                request.VersionColumn
            };
            sql.Append("locked AS (SELECT t.").Append(pkCol).Append(", t.").Append(verCol);
            foreach (int colIdx in projectedIndices)
            {
                string cName = request.Columns[colIdx].ColumnName;
                if (lockedCols.Add(cName))
                    sql.Append(", t.\"").Append(cName).Append('"');
            }
            sql.Append(" FROM ").Append(request.QualifiedTableName).Append(" t WHERE t.").Append(pkCol)
                .Append(" IN (SELECT a.").Append(pkCol).Append(" FROM anchor a) ORDER BY t.").Append(pkCol).Append(" ASC FOR UPDATE), ");

            sql.Append("pre AS (SELECT a.__ord, a.").Append(pkCol).Append(" AS __anchor_pk, a.__expected_ver, a.__saga_id, a.__entity_key, a.__key_hash, ");
            sql.Append("(l.").Append(pkCol).Append(" IS NOT NULL) AS __existed");
            sql.Append(", l.").Append(verCol).Append(" AS __pre_ver");
            foreach (int colIdx in projectedIndices)
            {
                string cName = request.Columns[colIdx].ColumnName;
                sql.Append(", l.\"").Append(cName).Append("\" AS \"pre_").Append(cName).Append('"');
            }
            sql.Append(" FROM anchor a LEFT JOIN locked l ON l.").Append(pkCol).Append(" = a.").Append(pkCol).Append("), ");

            void AppendInsertSelectCols()
            {
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    if (i > 0) sql.Append(", ");
                    sql.Append('"').Append(request.Columns[activeIndices[i]].ColumnName).Append('"');
                }
                sql.Append(") SELECT ");
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    if (i > 0) sql.Append(", ");
                    var colSpec = request.Columns[activeIndices[i]];
                    if (colSpec.IsVersion && hasNumericVersion)
                        sql.Append("COALESCE(NULLIF(a.\"").Append(colSpec.ColumnName).Append("\", 0), 1)");
                    else
                        sql.Append("a.\"").Append(colSpec.ColumnName).Append('"');
                }
            }

            void AppendReturningCols(string isInsertExpr)
            {
                sql.Append("RETURNING ").Append(isInsertExpr).Append(" AS __is_insert");
                sql.Append(", ").Append(request.QualifiedTableName).Append('.').Append(verCol).Append(" AS __post_ver");
                foreach (int colIdx in projectedIndices)
                {
                    string cName = request.Columns[colIdx].ColumnName;
                    sql.Append(", ").Append(request.QualifiedTableName).Append(".\"").Append(cName).Append("\" AS \"post_").Append(cName).Append('"');
                }
            }

            sql.Append("inserted AS (INSERT INTO ").Append(request.QualifiedTableName).Append(" (");
            AppendInsertSelectCols();
            sql.Append(" FROM anchor a JOIN pre p ON p.__ord = a.__ord WHERE NOT p.__existed");
            if (hasAnyNullExpectedVersion)
                sql.Append(" AND a.__expected_ver IS NOT NULL");
            sql.Append(" ON CONFLICT (").Append(pkCol).Append(") DO NOTHING ");
            AppendReturningCols("TRUE");
            sql.Append("), ");

            if (hasAnyNullExpectedVersion)
            {
                var noOccSetClauses = new List<string>(activeIndices.Count);
                var noOccChangePredicates = new List<string>(activeIndices.Count);
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    var colSpec = request.Columns[activeIndices[i]];
                    if (colSpec.IsPrimaryKey || colSpec.IsVersion)
                        continue;

                    string col = $"\"{colSpec.ColumnName}\"";
                    string targetCol = $"{request.QualifiedTableName}.{col}";
                    string excludedCol = $"EXCLUDED.{col}";
                    switch (colSpec.MergeRule)
                    {
                        case ESagaMergeRule.ImmutableOnUpdate:
                            break;
                        case ESagaMergeRule.PreserveExistingWhenNull:
                            noOccSetClauses.Add($"{col} = COALESCE({excludedCol}, {targetCol})");
                            noOccChangePredicates.Add($"({excludedCol} IS NOT NULL AND {targetCol} IS DISTINCT FROM {excludedCol})");
                            break;
                        case ESagaMergeRule.IncrementOnUpdate:
                            noOccSetClauses.Add($"{col} = COALESCE({targetCol}, 0) + COALESCE({excludedCol}, 0)");
                            noOccChangePredicates.Add($"(COALESCE({excludedCol}, 0) <> 0)");
                            break;
                        default:
                            noOccSetClauses.Add($"{col} = {excludedCol}");
                            noOccChangePredicates.Add($"({targetCol} IS DISTINCT FROM {excludedCol})");
                            break;
                    }
                }
                noOccSetClauses.Add($"{verCol} = {request.QualifiedTableName}.{verCol} + 1");

                sql.Append("inserted_noocc AS (INSERT INTO ").Append(request.QualifiedTableName).Append(" (");
                AppendInsertSelectCols();
                sql.Append(" FROM anchor a JOIN pre p ON p.__ord = a.__ord WHERE NOT p.__existed AND a.__expected_ver IS NULL ON CONFLICT (")
                    .Append(pkCol).Append(") DO UPDATE SET ").Append(string.Join(", ", noOccSetClauses)).Append(' ');
                if (noOccChangePredicates.Count > 0)
                    sql.Append("WHERE (").Append(string.Join(" OR ", noOccChangePredicates)).Append(") ");
                AppendReturningCols("(xmax = 0)");
                sql.Append("), ");
            }

            var updateSetClauses = new List<string>(activeIndices.Count);
            var updateChangePredicates = new List<string>(activeIndices.Count);
            for (int i = 0; i < activeIndices.Count; i++)
            {
                var colSpec = request.Columns[activeIndices[i]];
                if (colSpec.IsPrimaryKey || colSpec.IsVersion)
                    continue;

                string col = $"\"{colSpec.ColumnName}\"";
                string targetCol = $"{request.QualifiedTableName}.{col}";
                string anchorCol = $"a.{col}";

                switch (colSpec.MergeRule)
                {
                    case ESagaMergeRule.ImmutableOnUpdate:
                        break;
                    case ESagaMergeRule.PreserveExistingWhenNull:
                        updateSetClauses.Add($"{col} = COALESCE({anchorCol}, {targetCol})");
                        updateChangePredicates.Add($"({anchorCol} IS NOT NULL AND {targetCol} IS DISTINCT FROM {anchorCol})");
                        break;
                    case ESagaMergeRule.IncrementOnUpdate:
                        updateSetClauses.Add($"{col} = COALESCE({targetCol}, 0) + COALESCE({anchorCol}, 0)");
                        updateChangePredicates.Add($"(COALESCE({anchorCol}, 0) <> 0)");
                        break;
                    default:
                        updateSetClauses.Add($"{col} = {anchorCol}");
                        updateChangePredicates.Add($"({targetCol} IS DISTINCT FROM {anchorCol})");
                        break;
                }
            }
            updateSetClauses.Add($"{verCol} = {request.QualifiedTableName}.{verCol} + 1");

            sql.Append("updated AS (UPDATE ").Append(request.QualifiedTableName)
                .Append(" SET ").Append(string.Join(", ", updateSetClauses))
                .Append(" FROM anchor a JOIN pre p ON p.__ord = a.__ord WHERE ")
                .Append(request.QualifiedTableName).Append('.').Append(pkCol).Append(" = a.").Append(pkCol)
                .Append(" AND p.__existed AND (a.__expected_ver IS NULL OR ")
                .Append(request.QualifiedTableName).Append('.').Append(verCol).Append(" = a.__expected_ver)");
            if (updateChangePredicates.Count > 0)
                sql.Append(" AND (").Append(string.Join(" OR ", updateChangePredicates)).Append(')');
            sql.Append(' ');
            AppendReturningCols("FALSE");
            sql.Append("), upserted AS (SELECT * FROM inserted");
            if (hasAnyNullExpectedVersion)
                sql.Append(" UNION ALL SELECT * FROM inserted_noocc");
            sql.Append(" UNION ALL SELECT * FROM updated)");
        }
        else
        {
            sql.Append("pre AS (SELECT a.__ord, a.").Append(pkCol).Append(" AS __anchor_pk, a.__expected_ver, a.__saga_id, a.__entity_key, a.__key_hash, ");
            sql.Append("(t.").Append(pkCol).Append(" IS NOT NULL) AS __existed");
            if (hasNumericVersion)
                sql.Append(", t.").Append(verCol).Append(" AS __pre_ver");
            foreach (int colIdx in projectedIndices)
            {
                string cName = request.Columns[colIdx].ColumnName;
                sql.Append(", t.\"").Append(cName).Append("\" AS \"pre_").Append(cName).Append('"');
            }
            sql.Append(" FROM anchor a LEFT JOIN ").Append(request.QualifiedTableName).Append(" t ON t.").Append(pkCol).Append(" = a.").Append(pkCol).Append("), ");

            sql.Append("upserted AS (INSERT INTO ").Append(request.QualifiedTableName).Append(" (");
            for (int i = 0; i < activeIndices.Count; i++)
            {
                if (i > 0) sql.Append(", ");
                sql.Append('"').Append(request.Columns[activeIndices[i]].ColumnName).Append('"');
            }
            sql.Append(") SELECT ");
            for (int i = 0; i < activeIndices.Count; i++)
            {
                if (i > 0) sql.Append(", ");
                var colSpec = request.Columns[activeIndices[i]];
                if (colSpec.IsVersion && hasNumericVersion)
                    sql.Append("COALESCE(NULLIF(a.\"").Append(colSpec.ColumnName).Append("\", 0), 1)");
                else
                    sql.Append("a.\"").Append(colSpec.ColumnName).Append('"');
            }
            sql.Append(" FROM anchor a LEFT JOIN pre p ON p.__ord = a.__ord ");
            sql.Append("ON CONFLICT (").Append(pkCol).Append(") ");

            var setClauses = new List<string>(activeIndices.Count);
            var changePredicates = new List<string>(activeIndices.Count);

            for (int i = 0; i < activeIndices.Count; i++)
            {
                var colSpec = request.Columns[activeIndices[i]];
                if (colSpec.IsPrimaryKey || colSpec.IsVersion)
                    continue;

                string col = $"\"{colSpec.ColumnName}\"";
                string targetCol = $"{request.QualifiedTableName}.{col}";
                string excludedCol = $"EXCLUDED.{col}";

                switch (colSpec.MergeRule)
                {
                    case ESagaMergeRule.ImmutableOnUpdate:
                        break;
                    case ESagaMergeRule.PreserveExistingWhenNull:
                        setClauses.Add($"{col} = COALESCE({excludedCol}, {targetCol})");
                        changePredicates.Add($"({excludedCol} IS NOT NULL AND {targetCol} IS DISTINCT FROM {excludedCol})");
                        break;
                    case ESagaMergeRule.IncrementOnUpdate:
                        setClauses.Add($"{col} = COALESCE({targetCol}, 0) + COALESCE({excludedCol}, 0)");
                        changePredicates.Add($"(COALESCE({excludedCol}, 0) <> 0)");
                        break;
                    default:
                        setClauses.Add($"{col} = {excludedCol}");
                        changePredicates.Add($"({targetCol} IS DISTINCT FROM {excludedCol})");
                        break;
                }
            }

            if (hasNumericVersion)
                setClauses.Add($"{verCol} = {request.QualifiedTableName}.{verCol} + 1");

            if (setClauses.Count == 0)
            {
                sql.Append("DO NOTHING ");
            }
            else
            {
                sql.Append("DO UPDATE SET ").Append(string.Join(", ", setClauses)).Append(' ');
                if (changePredicates.Count > 0)
                    sql.Append("WHERE (").Append(string.Join(" OR ", changePredicates)).Append(") ");
            }

            sql.Append("RETURNING (xmax = 0) AS __is_insert");
            if (hasNumericVersion)
                sql.Append(", ").Append(request.QualifiedTableName).Append('.').Append(verCol).Append(" AS __post_ver");
            foreach (int colIdx in projectedIndices)
            {
                string cName = request.Columns[colIdx].ColumnName;
                sql.Append(", ").Append(request.QualifiedTableName).Append(".\"").Append(cName).Append("\" AS \"post_").Append(cName).Append('"');
            }
            sql.Append(')');
        }

        if (emitCteOutbox)
        {
            string eventPrefix = !string.IsNullOrWhiteSpace(request.OutboxEventPrefix)
                ? request.OutboxEventPrefix
                : request.TableName;

            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_type", request.TableName, NpgsqlDbType.Varchar));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_ins", $"{eventPrefix}:Inserted", NpgsqlDbType.Varchar));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_upd", $"{eventPrefix}:Updated", NpgsqlDbType.Varchar));
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_status", "NEW", NpgsqlDbType.Varchar));

            sql.Append(", outbox_ins AS (INSERT INTO public.saga_outbox (");
            sql.Append("saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status) ");
            sql.Append("SELECT p.__saga_id, @__outbox_entity_type, p.__key_hash, p.__entity_key, ");
            if (hasNumericVersion)
            {
                sql.Append("CASE WHEN u.__is_insert THEN 0 ELSE COALESCE(p.__pre_ver, 0) END, ");
                sql.Append("COALESCE(u.__post_ver, 1), COALESCE(u.__post_ver, 1), ");
            }
            else
            {
                sql.Append("CASE WHEN u.__is_insert THEN 0 ELSE 1 END, ");
                sql.Append("CASE WHEN u.__is_insert THEN 1 ELSE 2 END, ");
                sql.Append("CASE WHEN u.__is_insert THEN 1 ELSE 2 END, ");
            }
            sql.Append("CASE WHEN u.__is_insert THEN @__outbox_event_ins ELSE @__outbox_event_upd END, ");
            sql.Append("jsonb_build_object('entity_key', p.__entity_key, 'is_insert', u.__is_insert), ");
            sql.Append("@__outbox_status ");
            sql.Append("FROM pre p JOIN upserted u ON u.\"post_").Append(request.PrimaryKeyColumn).Append("\" = p.__anchor_pk ");
            sql.Append("RETURNING outbox_id)");
        }

        sql.Append(" SELECT p.__ord, p.__entity_key, p.__existed, ");
        sql.Append("(u.\"post_").Append(request.PrimaryKeyColumn).Append("\" IS NOT NULL) AS __has_upsert, ");
        sql.Append("u.__is_insert");
        if (hasNumericVersion)
            sql.Append(", p.__pre_ver, u.__post_ver");
        else
            sql.Append(", CAST(0 AS BIGINT) AS __pre_ver, CAST(CASE WHEN u.__is_insert THEN 1 ELSE 2 END AS BIGINT) AS __post_ver");

        if (occEnabled)
        {
            sql.Append(", CASE WHEN (p.__existed AND u.\"post_").Append(request.PrimaryKeyColumn).Append("\" IS NULL AND p.__expected_ver IS NOT NULL AND p.__pre_ver <> p.__expected_ver) ");
            sql.Append("OR (NOT p.__existed AND u.\"post_").Append(request.PrimaryKeyColumn).Append("\" IS NULL AND p.__expected_ver IS NOT NULL) ");
            sql.Append("THEN CAST(('").Append(OccConflictSentinel).Append("' || p.__ord::text) AS BIGINT) ELSE 0 END AS __occ_guard");
        }
        else
        {
            sql.Append(", CAST(0 AS BIGINT) AS __occ_guard");
        }

        foreach (int colIdx in projectedIndices)
        {
            string cName = request.Columns[colIdx].ColumnName;
            sql.Append(", p.\"pre_").Append(cName).Append('"');
        }
        foreach (int colIdx in projectedIndices)
        {
            string cName = request.Columns[colIdx].ColumnName;
            sql.Append(", u.\"post_").Append(cName).Append('"');
        }

        sql.Append(" FROM pre p LEFT JOIN upserted u ON u.\"post_").Append(request.PrimaryKeyColumn).Append("\" = p.__anchor_pk ");
        sql.Append("ORDER BY p.__ord ASC;");

        return (new NpOnDbCommand(engine, sql.ToString(), parameters), projectedIndices);
    }

    private static SagaMergeBatchResult MaterializeBatchResult(
        SagaMergeExecutionRequest request,
        List<int> projectedIndices,
        INpOnWrapperResult result,
        bool emitCteOutbox,
        int explicitOutboxCount)
    {
        if (result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rawRows)
            return new SagaMergeBatchResult { OutboxInsertedCount = explicitOutboxCount };

        const int fixedColCount = 8;
        int projCount = projectedIndices.Count;
        int insertedCount = 0;
        int updatedCount = 0;
        int noOpCount = 0;
        int outboxCount = explicitOutboxCount;
        var audits = new List<SagaMergeAuditRecord>(rawRows.Count);

        for (int r = 0; r < rawRows.Count; r++)
        {
            var row = rawRows[r];
            if (row.Length < fixedColCount + projCount * 2)
                continue;

            string entityKey = row[1]?.ToString() ?? string.Empty;
            bool existed = row[2] is bool exB && exB;
            bool hasUpsert = row[3] is bool huB && huB;
            bool isInsert = row[4] is bool insB && insB;
            long preVer = row[5] != null && row[5] != DBNull.Value ? Convert.ToInt64(row[5], CultureInfo.InvariantCulture) : 0L;
            long postVer = row[6] != null && row[6] != DBNull.Value ? Convert.ToInt64(row[6], CultureInfo.InvariantCulture) : (isInsert ? 1L : preVer);

            if (!hasUpsert)
            {
                noOpCount++;
                audits.Add(new SagaMergeAuditRecord(
                    request.TableName, entityKey, EMergeClassification.NoOp,
                    existed ? preVer : 0L, existed ? preVer : 0L, [], null, false));
                continue;
            }

            if (isInsert)
            {
                var deltas = new List<SagaMergeDeltaField>(projCount);
                for (int c = 0; c < projCount; c++)
                {
                    var spec = request.Columns[projectedIndices[c]];
                    object? postVal = SagaAdapterHelpers.NormalizeDbCell(row[fixedColCount + projCount + c]);
                    if (postVal != null)
                    {
                        deltas.Add(new SagaMergeDeltaField(
                            spec.ColumnName, null, SagaAdapterHelpers.ApplyMask(postVal, spec.MaskMode), spec.MaskMode));
                    }
                }

                insertedCount++;
                if (emitCteOutbox) outboxCount++;
                audits.Add(new SagaMergeAuditRecord(
                    request.TableName, entityKey, EMergeClassification.Inserted,
                    0L, postVer, deltas, SagaAdapterHelpers.SerializeDeltasJson(deltas), emitCteOutbox));
            }
            else
            {
                var deltas = new List<SagaMergeDeltaField>();
                for (int c = 0; c < projCount; c++)
                {
                    var spec = request.Columns[projectedIndices[c]];
                    if (spec.IsPrimaryKey || spec.IsVersion || spec.IsIgnored)
                        continue;

                    object? preVal = SagaAdapterHelpers.NormalizeDbCell(row[fixedColCount + c]);
                    object? postVal = SagaAdapterHelpers.NormalizeDbCell(row[fixedColCount + projCount + c]);
                    if (SagaAdapterHelpers.AreValuesEqual(preVal, postVal))
                        continue;

                    deltas.Add(new SagaMergeDeltaField(
                        spec.ColumnName,
                        SagaAdapterHelpers.ApplyMask(preVal, spec.MaskMode),
                        SagaAdapterHelpers.ApplyMask(postVal, spec.MaskMode),
                        spec.MaskMode));
                }

                updatedCount++;
                if (emitCteOutbox) outboxCount++;
                audits.Add(new SagaMergeAuditRecord(
                    request.TableName, entityKey, EMergeClassification.Updated,
                    preVer, postVer, deltas, SagaAdapterHelpers.SerializeDeltasJson(deltas), emitCteOutbox));
            }
        }

        return new SagaMergeBatchResult
        {
            InsertedCount = insertedCount,
            UpdatedCount = updatedCount,
            NoOpCount = noOpCount,
            OutboxInsertedCount = outboxCount,
            AuditRecords = audits
        };
    }

    private static async Task ThrowIfOccMismatchAsync(
        IDbFactoryWrapper repository,
        SagaMergeExecutionRequest request,
        bool isSentinelError,
        int? sentinelOrdinal)
    {
        long? sentinelProbedActual = null;
        if (sentinelOrdinal.HasValue && sentinelOrdinal.Value >= 0 && sentinelOrdinal.Value < request.Entities.Count)
        {
            var e = request.Entities[sentinelOrdinal.Value];
            if (e.ExpectedVersion.HasValue)
            {
                sentinelProbedActual = await ReadVersionAsync(
                    repository,
                    request.QualifiedTableName,
                    request.PrimaryKeyColumn,
                    e.PrimaryKeyValue,
                    request.VersionColumn).ConfigureAwait(false);

                if (sentinelProbedActual.HasValue && sentinelProbedActual.Value != e.ExpectedVersion.Value)
                {
                    throw new SagaAdapterConflictException(
                        request.TableName,
                        e.EntityKey,
                        e.ExpectedVersion.Value,
                        sentinelProbedActual.Value);
                }
            }
        }

        for (int i = 0; i < request.Entities.Count; i++)
        {
            if (sentinelOrdinal.HasValue && i == sentinelOrdinal.Value)
                continue;

            var e = request.Entities[i];
            if (!e.ExpectedVersion.HasValue)
                continue;

            long? actualVer = await ReadVersionAsync(
                repository,
                request.QualifiedTableName,
                request.PrimaryKeyColumn,
                e.PrimaryKeyValue,
                request.VersionColumn).ConfigureAwait(false);

            if (actualVer.HasValue && actualVer.Value != e.ExpectedVersion.Value)
            {
                throw new SagaAdapterConflictException(
                    request.TableName,
                    e.EntityKey,
                    e.ExpectedVersion.Value,
                    actualVer.Value);
            }
        }

        if (isSentinelError && request.Entities.Count > 0)
        {
            var target = sentinelOrdinal.HasValue && sentinelOrdinal.Value >= 0 && sentinelOrdinal.Value < request.Entities.Count
                ? request.Entities[sentinelOrdinal.Value]
                : (request.Entities.FirstOrDefault(e => e.ExpectedVersion.HasValue) ?? request.Entities[0]);

            long? actualVer = sentinelProbedActual;
            if (!actualVer.HasValue)
            {
                actualVer = await ReadVersionAsync(
                    repository,
                    request.QualifiedTableName,
                    request.PrimaryKeyColumn,
                    target.PrimaryKeyValue,
                    request.VersionColumn).ConfigureAwait(false);
            }

            throw new SagaAdapterConflictException(
                request.TableName,
                target.EntityKey,
                target.ExpectedVersion ?? 0L,
                actualVer);
        }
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
            end++;

        return end > start && int.TryParse(errDetail.AsSpan(start, end - start), out int ordinal)
            ? ordinal
            : null;
    }

    private static bool TryExtractFirstScalar(INpOnWrapperResult result, string columnName, out object? value)
    {
        value = null;
        if (result is not INpOnTableWrapper table)
            return false;

        if (table.RawData is { Count: > 0 } rawRows)
        {
            int colIdx = 0;
            if (table.NameToIndexMap != null && table.NameToIndexMap.TryGetValue(columnName, out int mappedIdx))
                colIdx = mappedIdx;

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

    private static (object Value, NpgsqlDbType DbType) NormalizeParameter(object? rawVal, Type memberType)
    {
        NpgsqlDbType inferredType = MapClrTypeToNpgsqlDbType(memberType);
        if (rawVal == null || rawVal == DBNull.Value)
            return (DBNull.Value, inferredType);

        var (normalized, detectedType) = PostgresUtils.NormalizeForNpgsql(rawVal);
        return (normalized ?? DBNull.Value, detectedType != NpgsqlDbType.Unknown ? detectedType : inferredType);
    }

    private static NpgsqlDbType MapClrTypeToNpgsqlDbType(Type memberType)
    {
        Type t = Nullable.GetUnderlyingType(memberType) ?? memberType;
        if (t.IsEnum)
            t = Enum.GetUnderlyingType(t);

        if (t == typeof(Guid)) return NpgsqlDbType.Uuid;
        if (t == typeof(string)) return NpgsqlDbType.Text;
        if (t == typeof(int)) return NpgsqlDbType.Integer;
        if (t == typeof(long)) return NpgsqlDbType.Bigint;
        if (t == typeof(short) || t == typeof(byte) || t == typeof(sbyte)) return NpgsqlDbType.Smallint;
        if (t == typeof(bool)) return NpgsqlDbType.Boolean;
        if (t == typeof(decimal)) return NpgsqlDbType.Numeric;
        if (t == typeof(double)) return NpgsqlDbType.Double;
        if (t == typeof(float)) return NpgsqlDbType.Real;
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return NpgsqlDbType.TimestampTz;
        if (t == typeof(DateOnly)) return NpgsqlDbType.Date;
        if (t == typeof(TimeOnly)) return NpgsqlDbType.Time;
        if (t == typeof(TimeSpan)) return NpgsqlDbType.Interval;
        if (t == typeof(byte[])) return NpgsqlDbType.Bytea;
        return NpgsqlDbType.Text;
    }

    private static string GetExplicitPostgresCast(NpgsqlDbType dbType) => dbType switch
    {
        NpgsqlDbType.Uuid => "UUID",
        NpgsqlDbType.Integer => "INTEGER",
        NpgsqlDbType.Bigint => "BIGINT",
        NpgsqlDbType.Smallint => "SMALLINT",
        NpgsqlDbType.Boolean => "BOOLEAN",
        NpgsqlDbType.Numeric => "NUMERIC",
        NpgsqlDbType.Double => "DOUBLE PRECISION",
        NpgsqlDbType.Real => "REAL",
        NpgsqlDbType.TimestampTz => "TIMESTAMPTZ",
        NpgsqlDbType.Date => "DATE",
        NpgsqlDbType.Time => "TIME",
        NpgsqlDbType.Interval => "INTERVAL",
        NpgsqlDbType.Bytea => "BYTEA",
        NpgsqlDbType.Jsonb => "JSONB",
        _ => "TEXT"
    };
}
