using System.Buffers;
using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.PostgresExtCm.Results;
using NpgsqlTypes;

namespace Common.Extensions.NpOn.Saga;

public sealed record SagaMergeRowOutcome(
    string EntityType,
    string EntityKey,
    EMergeClassification Classification,
    long FromVersion,
    long ToVersion,
    IReadOnlyList<SagaFieldDelta> Deltas,
    string? ChangedFieldsJson,
    bool OutboxWritten);

internal sealed record SagaPostgresMergeCommandBatch(
    IBaseNpOnDbCommand Command,
    CompiledSagaMetadata Metadata,
    IReadOnlyList<string> ProjectedColumns,
    IReadOnlyList<SagaOccGuardDescriptor> Guards,
    bool EmitsOutbox,
    string ActorId);

/// <summary>
/// Single-round-trip PostgreSQL <c>WITH pre AS (...), upserted AS (INSERT ... ON CONFLICT ... DO UPDATE ... WHERE (...) RETURNING (xmax = 0))</c>
/// CTE executor that enforces <see cref="ESagaMergeRule"/>, computes true DB-level pre/post deltas,
/// suppresses <see cref="EMergeClassification.NoOp"/> version bumps and outbox/audit writes,
/// and triggers atomic transaction rollback on OCC mismatch.
/// </summary>
public static class SagaPostgresMergeExecutor
{
    public static async Task<IReadOnlyList<SagaMergeRowOutcome>> ExecuteMergeWithDeltaAuditAsync<TDomain>(
        IPostgresFactoryWrapper repository,
        IReadOnlyList<TDomain> domains,
        IReadOnlyDictionary<Guid, long>? expectedVersions = null,
        bool isUseDefaultWhenNull = false,
        bool? autoOccOverride = null,
        bool emitOutbox = true,
        string actorId = "system",
        SagaAuditChannel? auditChannel = null,
        IReadOnlyList<ISagaFieldPlugin>? plugins = null,
        CancellationToken cancellationToken = default) where TDomain : BaseDomain
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(domains);
        if (domains.Count == 0)
            return [];

        var meta = CompiledSagaMetadata.Resolve<TDomain>();
        var batch = BuildMergeReturningBatch(
            meta,
            domains,
            expectedVersions,
            isUseDefaultWhenNull,
            autoOccOverride ?? meta.AutoOcc,
            emitOutbox,
            actorId);

        Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>? results;
        try
        {
            results = await repository.ExecuteWithTransaction([batch.Command]).ConfigureAwait(false);
        }
        catch (Exception ex) when (PostgresSagaAdapterSupport.IsSerializationConflict(ex))
        {
            var g = batch.Guards.Count > 0 ? batch.Guards[0] : null;
            throw new SagaConcurrencyConflictException(
                g?.EntityType ?? meta.TableName,
                g?.EntityKey ?? string.Empty,
                g?.ExpectedVersion ?? 0L);
        }

        if (results == null || !results.TryGetValue(batch.Command, out var wrapper))
            throw new InvalidOperationException($"PostgreSQL MERGE returning CTE returned no result for '{meta.TableName}'.");

        try
        {
            if (!wrapper.Status)
            {
                if (PostgresSagaAdapterSupport.IsSerializationConflict(wrapper.LastException))
                {
                    var g = batch.Guards.Count > 0 ? batch.Guards[0] : null;
                    throw new SagaConcurrencyConflictException(
                        g?.EntityType ?? meta.TableName,
                        g?.EntityKey ?? string.Empty,
                        g?.ExpectedVersion ?? 0L);
                }

                string? errDetail = wrapper.ErrorMessage ?? wrapper.LastException?.Message;
                bool isSentinelError = errDetail != null &&
                    errDetail.Contains(SagaOptimisticConcurrencyExecutor.OccConflictSentinel, StringComparison.Ordinal);
                int? sentinelOrdinal = isSentinelError
                    ? TryParseOccConflictOrdinal(errDetail)
                    : null;

                await ThrowIfOccMismatchAsync(repository, batch.Guards, isSentinelError, sentinelOrdinal).ConfigureAwait(false);
                throw wrapper.LastException ?? new InvalidOperationException(
                    $"PostgreSQL MERGE returning CTE failed on '{meta.TableName}': {errDetail ?? "unknown database error"}");
            }

            var outcomes = MaterializeOutcomes(batch, wrapper, plugins);
            EnqueueAudits(auditChannel, outcomes, actorId);
            return outcomes;
        }
        finally
        {
            foreach (var r in results.Values)
                r?.Dispose();
        }
    }

    internal static SagaPostgresMergeCommandBatch BuildMergeReturningBatch(
        CompiledSagaMetadata meta,
        IReadOnlyList<BaseDomain> domains,
        IReadOnlyDictionary<Guid, long>? expectedVersions,
        bool isUseDefaultWhenNull,
        bool useOcc,
        bool emitOutbox,
        string actorId)
    {
        int rowCount = domains.Count;
        int allColCount = meta.Columns.Count;
        bool hasNumericVersion = meta.HasVersionMember && !meta.IsUuidVersion;
        bool occEnabled = useOcc && hasNumericVersion;

        // Rent pooled extraction buffers (one per row) and return in finally
        var extractedRows = new object?[rowCount][];
        try
        {
            for (int r = 0; r < rowCount; r++)
            {
                var buf = ArrayPool<object?>.Shared.Rent(allColCount);
                extractedRows[r] = buf;
                meta.ExtractPooledRow(domains[r], buf);
            }

            // Determine active columns to include in INSERT / anchor
            var activeIndices = new List<int>(allColCount);
            for (int c = 0; c < allColCount; c++)
            {
                var desc = meta.Columns[c];
                if (desc.IsPrimaryKey || desc.IsVersion || isUseDefaultWhenNull ||
                    desc.MergeRule == ESagaMergeRule.PreserveExistingWhenNull)
                {
                    activeIndices.Add(c);
                    continue;
                }

                bool anyValue = false;
                for (int r = 0; r < rowCount; r++)
                {
                    if (extractedRows[r][c] != null)
                    {
                        anyValue = true;
                        break;
                    }
                }
                if (anyValue)
                    activeIndices.Add(c);
            }

            // Columns projected back from pre and upserted for DB-computed delta extraction (exclude [SagaIgnore])
            var projectedColumns = new List<string>(meta.NonIgnoredColumns.Count);
            var projectedIndices = new List<int>(meta.NonIgnoredColumns.Count);
            for (int c = 0; c < allColCount; c++)
            {
                if (!meta.Columns[c].IsIgnored)
                {
                    projectedColumns.Add(meta.Columns[c].ColumnName);
                    projectedIndices.Add(c);
                }
            }

            int pkIndex = -1;
            for (int c = 0; c < allColCount; c++)
            {
                if (string.Equals(meta.Columns[c].ColumnName, meta.PrimaryKeyColumn, StringComparison.OrdinalIgnoreCase))
                {
                    pkIndex = c;
                    break;
                }
            }
            if (pkIndex < 0)
                throw new InvalidOperationException($"Primary key '{meta.PrimaryKeyColumn}' not found in '{meta.DomainType.Name}'.");

            var parameters = new List<INpOnDbCommandParam>(rowCount * (activeIndices.Count + 4));
            var guards = new List<SagaOccGuardDescriptor>(rowCount);
            var sql = new StringBuilder(1024 + rowCount * 128);

            string pkCol = $"\"{meta.PrimaryKeyColumn}\"";
            string verCol = hasNumericVersion ? $"\"{meta.VersionColumn}\"" : string.Empty;

            // 1. Anchor CTE (VALUES)
            sql.Append("WITH anchor (__ord");
            foreach (int colIdx in activeIndices)
            {
                sql.Append(", \"").Append(meta.Columns[colIdx].ColumnName).Append('"');
            }
            sql.Append(", __expected_ver, __saga_id, __entity_key, __key_hash) AS (VALUES ");

            for (int r = 0; r < rowCount; r++)
            {
                if (r > 0) sql.Append(", ");

                object? pkVal = extractedRows[r][pkIndex];
                if (pkVal == null)
                    throw new InvalidOperationException($"Primary key '{meta.PrimaryKeyColumn}' cannot be null at row index {r}.");

                string entityKey = pkVal is Guid g ? g.ToString("D") : pkVal.ToString() ?? string.Empty;
                long keyHash = SagaKeyHasher.Hash64(entityKey.AsSpan());
                Guid sagaId = IndexerMode.CreateSagaId();

                long? expectedVer = null;
                if (occEnabled)
                {
                    if (pkVal is Guid pkGuid && expectedVersions != null && expectedVersions.TryGetValue(pkGuid, out long ev))
                    {
                        expectedVer = ev;
                    }
                    else
                    {
                        long? inlineVer = meta.GetBigIntVersion(domains[r]);
                        if (inlineVer.HasValue)
                            expectedVer = inlineVer.Value;
                    }

                    if (expectedVer.HasValue)
                    {
                        guards.Add(new SagaOccGuardDescriptor(
                            Command: null!,
                            EntityType: meta.TableName,
                            TableName: meta.QualifiedTableName,
                            PrimaryKeyColumn: meta.PrimaryKeyColumn,
                            PrimaryKeyValue: pkVal,
                            EntityKey: entityKey,
                            ExpectedVersion: expectedVer.Value,
                            VersionColumn: meta.VersionColumn,
                            RowOrdinal: r));
                    }
                }

                string ordParam = $"__m_ord_{r}";
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(ordParam, r, NpgsqlDbType.Integer));
                sql.Append("(@").Append(ordParam);

                for (int i = 0; i < activeIndices.Count; i++)
                {
                    int colIdx = activeIndices[i];
                    var colDesc = meta.Columns[colIdx];
                    object? rawVal = extractedRows[r][colIdx];
                    var (normVal, normType) = NormalizeParameter(rawVal, colDesc.MemberType);
                    string pName = $"__m_r{r}_c{i}";
                    parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(pName, normVal, normType));

                    if (r == 0)
                    {
                        string pgCast = GetExplicitPostgresCast(normType);
                        sql.Append(", CAST(@").Append(pName).Append(" AS ").Append(pgCast).Append(')');
                    }
                    else
                    {
                        sql.Append(", @").Append(pName);
                    }
                }

                string expParam = $"__m_exp_{r}";
                string sagaParam = $"__m_saga_{r}";
                string keyParam = $"__m_key_{r}";
                string hashParam = $"__m_hash_{r}";

                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(
                    expParam, expectedVer.HasValue ? expectedVer.Value : DBNull.Value, NpgsqlDbType.Bigint));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(sagaParam, sagaId, NpgsqlDbType.Uuid));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(keyParam, entityKey, NpgsqlDbType.Varchar));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(hashParam, keyHash, NpgsqlDbType.Bigint));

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

            bool hasAnyExpectedVersion = guards.Count > 0;
            bool hasAnyNullExpectedVersion = hasAnyExpectedVersion && guards.Count < rowCount;
            bool effectiveOccEnabled = occEnabled && hasAnyExpectedVersion;

            if (effectiveOccEnabled)
            {
                var lockedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    meta.PrimaryKeyColumn,
                    meta.VersionColumn
                };
                sql.Append("locked AS (SELECT t.").Append(pkCol).Append(", t.").Append(verCol);
                foreach (string col in projectedColumns)
                {
                    if (lockedCols.Add(col))
                        sql.Append(", t.\"").Append(col).Append('"');
                }
                sql.Append(" FROM ").Append(meta.QualifiedTableName).Append(" t WHERE t.").Append(pkCol)
                    .Append(" IN (SELECT a.").Append(pkCol).Append(" FROM anchor a) ORDER BY t.").Append(pkCol).Append(" ASC FOR UPDATE), ");

                // 2. Pre-state CTE (joins locked target snapshot BEFORE mutation)
                sql.Append("pre AS (SELECT a.__ord, a.").Append(pkCol).Append(" AS __anchor_pk, a.__expected_ver, a.__saga_id, a.__entity_key, a.__key_hash, ");
                sql.Append("(l.").Append(pkCol).Append(" IS NOT NULL) AS __existed");
                sql.Append(", l.").Append(verCol).Append(" AS __pre_ver");
                foreach (string col in projectedColumns)
                {
                    sql.Append(", l.\"").Append(col).Append("\" AS \"pre_").Append(col).Append('"');
                }
                sql.Append(" FROM anchor a LEFT JOIN locked l ON l.").Append(pkCol).Append(" = a.").Append(pkCol).Append("), ");

                void AppendInsertSelectCols()
                {
                    for (int i = 0; i < activeIndices.Count; i++)
                    {
                        if (i > 0) sql.Append(", ");
                        sql.Append('"').Append(meta.Columns[activeIndices[i]].ColumnName).Append('"');
                    }
                    sql.Append(") SELECT ");
                    for (int i = 0; i < activeIndices.Count; i++)
                    {
                        if (i > 0) sql.Append(", ");
                        var desc = meta.Columns[activeIndices[i]];
                        if (desc.IsVersion && hasNumericVersion)
                            sql.Append("COALESCE(NULLIF(a.\"").Append(desc.ColumnName).Append("\", 0), 1)");
                        else
                            sql.Append("a.\"").Append(desc.ColumnName).Append('"');
                    }
                }

                void AppendReturningCols(string isInsertExpr)
                {
                    sql.Append("RETURNING ").Append(isInsertExpr).Append(" AS __is_insert");
                    sql.Append(", ").Append(meta.QualifiedTableName).Append('.').Append(verCol).Append(" AS __post_ver");
                    foreach (string col in projectedColumns)
                    {
                        sql.Append(", ").Append(meta.QualifiedTableName).Append(".\"").Append(col).Append("\" AS \"post_").Append(col).Append('"');
                    }
                }

                // 3a. Inserted CTE (atomic ON CONFLICT DO NOTHING prevents silent overwrite on concurrent insert races)
                sql.Append("inserted AS (INSERT INTO ").Append(meta.QualifiedTableName).Append(" (");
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
                        var desc = meta.Columns[activeIndices[i]];
                        if (desc.IsPrimaryKey || desc.IsVersion)
                            continue;

                        string col = $"\"{desc.ColumnName}\"";
                        string targetCol = $"{meta.QualifiedTableName}.{col}";
                        string excludedCol = $"EXCLUDED.{col}";
                        switch (desc.MergeRule)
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
                    noOccSetClauses.Add($"{verCol} = {meta.QualifiedTableName}.{verCol} + 1");

                    sql.Append("inserted_noocc AS (INSERT INTO ").Append(meta.QualifiedTableName).Append(" (");
                    AppendInsertSelectCols();
                    sql.Append(" FROM anchor a JOIN pre p ON p.__ord = a.__ord WHERE NOT p.__existed AND a.__expected_ver IS NULL ON CONFLICT (")
                        .Append(pkCol).Append(") DO UPDATE SET ").Append(string.Join(", ", noOccSetClauses)).Append(' ');
                    if (noOccChangePredicates.Count > 0)
                        sql.Append("WHERE (").Append(string.Join(" OR ", noOccChangePredicates)).Append(") ");
                    AppendReturningCols("(xmax = 0)");
                    sql.Append("), ");
                }

                // 3b. Updated CTE (enforces target version_id = a.__expected_ver and change predicates including [SagaIgnore] columns)
                var updateSetClauses = new List<string>(activeIndices.Count);
                var updateChangePredicates = new List<string>(activeIndices.Count);
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    var desc = meta.Columns[activeIndices[i]];
                    if (desc.IsPrimaryKey || desc.IsVersion)
                        continue;

                    string col = $"\"{desc.ColumnName}\"";
                    string targetCol = $"{meta.QualifiedTableName}.{col}";
                    string anchorCol = $"a.{col}";

                    switch (desc.MergeRule)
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
                updateSetClauses.Add($"{verCol} = {meta.QualifiedTableName}.{verCol} + 1");

                sql.Append("updated AS (UPDATE ").Append(meta.QualifiedTableName)
                    .Append(" SET ").Append(string.Join(", ", updateSetClauses))
                    .Append(" FROM anchor a JOIN pre p ON p.__ord = a.__ord WHERE ")
                    .Append(meta.QualifiedTableName).Append('.').Append(pkCol).Append(" = a.").Append(pkCol)
                    .Append(" AND p.__existed AND (a.__expected_ver IS NULL OR ")
                    .Append(meta.QualifiedTableName).Append('.').Append(verCol).Append(" = a.__expected_ver)");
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
                // 2. Pre-state CTE (joins target table BEFORE mutation)
                sql.Append("pre AS (SELECT a.__ord, a.").Append(pkCol).Append(" AS __anchor_pk, a.__expected_ver, a.__saga_id, a.__entity_key, a.__key_hash, ");
                sql.Append("(t.").Append(pkCol).Append(" IS NOT NULL) AS __existed");
                if (hasNumericVersion)
                {
                    sql.Append(", t.").Append(verCol).Append(" AS __pre_ver");
                }
                foreach (string col in projectedColumns)
                {
                    sql.Append(", t.\"").Append(col).Append("\" AS \"pre_").Append(col).Append('"');
                }
                sql.Append(" FROM anchor a LEFT JOIN ").Append(meta.QualifiedTableName).Append(" t ON t.").Append(pkCol).Append(" = a.").Append(pkCol);
                sql.Append("), ");

                // 3. Upserted CTE (INSERT ... ON CONFLICT ... DO UPDATE SET ... WHERE (<change_predicates>) RETURNING (xmax = 0))
                sql.Append("upserted AS (INSERT INTO ").Append(meta.QualifiedTableName).Append(" (");
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    if (i > 0) sql.Append(", ");
                    sql.Append('"').Append(meta.Columns[activeIndices[i]].ColumnName).Append('"');
                }
                sql.Append(") SELECT ");
                for (int i = 0; i < activeIndices.Count; i++)
                {
                    if (i > 0) sql.Append(", ");
                    var desc = meta.Columns[activeIndices[i]];
                    if (desc.IsVersion && hasNumericVersion)
                    {
                        sql.Append("COALESCE(NULLIF(a.\"").Append(desc.ColumnName).Append("\", 0), 1)");
                    }
                    else
                    {
                        sql.Append("a.\"").Append(desc.ColumnName).Append('"');
                    }
                }
                sql.Append(" FROM anchor a LEFT JOIN pre p ON p.__ord = a.__ord ");
                sql.Append("ON CONFLICT (").Append(pkCol).Append(") ");

                var setClauses = new List<string>(activeIndices.Count);
                var changePredicates = new List<string>(activeIndices.Count);

                for (int i = 0; i < activeIndices.Count; i++)
                {
                    var desc = meta.Columns[activeIndices[i]];
                    if (desc.IsPrimaryKey || desc.IsVersion)
                        continue;

                    string col = $"\"{desc.ColumnName}\"";
                    string targetCol = $"{meta.QualifiedTableName}.{col}";
                    string excludedCol = $"EXCLUDED.{col}";

                    switch (desc.MergeRule)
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
                        default: // ESagaMergeRule.Overwrite
                            setClauses.Add($"{col} = {excludedCol}");
                            changePredicates.Add($"({targetCol} IS DISTINCT FROM {excludedCol})");
                            break;
                    }
                }

                if (hasNumericVersion)
                {
                    setClauses.Add($"{verCol} = {meta.QualifiedTableName}.{verCol} + 1");
                }

                if (setClauses.Count == 0)
                {
                    sql.Append("DO NOTHING ");
                }
                else
                {
                    sql.Append("DO UPDATE SET ").Append(string.Join(", ", setClauses)).Append(' ');
                    if (changePredicates.Count > 0)
                    {
                        sql.Append("WHERE (").Append(string.Join(" OR ", changePredicates)).Append(") ");
                    }
                }

                sql.Append("RETURNING (xmax = 0) AS __is_insert");
                if (hasNumericVersion)
                {
                    sql.Append(", ").Append(meta.QualifiedTableName).Append('.').Append(verCol).Append(" AS __post_ver");
                }
                foreach (string col in projectedColumns)
                {
                    sql.Append(", ").Append(meta.QualifiedTableName).Append(".\"").Append(col).Append("\" AS \"post_").Append(col).Append('"');
                }
                sql.Append(')');
            }

            // 4. Optional Transactional Outbox CTE inserted ONLY for rows that actually Inserted/Updated (NoOp skipped)
            if (emitOutbox)
            {
                string eventPrefix = !string.IsNullOrWhiteSpace(meta.OutboxEventPrefix)
                    ? meta.OutboxEventPrefix
                    : meta.TableName;

                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_entity_type", meta.TableName, NpgsqlDbType.Varchar));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_ins", $"{eventPrefix}:Inserted", NpgsqlDbType.Varchar));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_event_upd", $"{eventPrefix}:Updated", NpgsqlDbType.Varchar));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("__outbox_status", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar));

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
                sql.Append("FROM pre p JOIN upserted u ON u.\"post_").Append(meta.PrimaryKeyColumn).Append("\" = p.__anchor_pk ");
                sql.Append("RETURNING outbox_id)");
            }

            // 5. Final SELECT + OCC Sentinel Guard (aborts entire PG transaction on version mismatch)
            sql.Append(" SELECT p.__ord, p.__entity_key, p.__existed, ");
            sql.Append("(u.\"post_").Append(meta.PrimaryKeyColumn).Append("\" IS NOT NULL) AS __has_upsert, ");
            sql.Append("u.__is_insert");
            if (hasNumericVersion)
            {
                sql.Append(", p.__pre_ver, u.__post_ver");
            }
            else
            {
                sql.Append(", CAST(0 AS BIGINT) AS __pre_ver, CAST(CASE WHEN u.__is_insert THEN 1 ELSE 2 END AS BIGINT) AS __post_ver");
            }

            if (effectiveOccEnabled)
            {
                sql.Append(", CASE WHEN (p.__existed AND u.\"post_").Append(meta.PrimaryKeyColumn).Append("\" IS NULL AND p.__expected_ver IS NOT NULL AND p.__pre_ver <> p.__expected_ver) ");
                sql.Append("OR (NOT p.__existed AND u.\"post_").Append(meta.PrimaryKeyColumn).Append("\" IS NULL AND p.__expected_ver IS NOT NULL) ");
                sql.Append("THEN CAST(('").Append(SagaOptimisticConcurrencyExecutor.OccConflictSentinel).Append("' || p.__ord::text) AS BIGINT) ELSE 0 END AS __occ_guard");
            }
            else
            {
                sql.Append(", CAST(0 AS BIGINT) AS __occ_guard");
            }

            foreach (string col in projectedColumns)
            {
                sql.Append(", p.\"pre_").Append(col).Append('"');
            }
            foreach (string col in projectedColumns)
            {
                sql.Append(", u.\"post_").Append(col).Append('"');
            }

            sql.Append(" FROM pre p LEFT JOIN upserted u ON u.\"post_").Append(meta.PrimaryKeyColumn).Append("\" = p.__anchor_pk ");
            sql.Append("ORDER BY p.__ord ASC;");

            var command = new NpOnDbCommand(EDb.Postgres, sql.ToString(), parameters);
            for (int g = 0; g < guards.Count; g++)
            {
                guards[g] = guards[g] with { Command = command };
            }

            return new SagaPostgresMergeCommandBatch(command, meta, projectedColumns, guards, emitOutbox, actorId);
        }
        finally
        {
            for (int r = 0; r < rowCount; r++)
            {
                if (extractedRows[r] != null)
                {
                    ArrayPool<object?>.Shared.Return(extractedRows[r], clearArray: true);
                }
            }
        }
    }

    internal static IReadOnlyList<SagaMergeRowOutcome> MaterializeOutcomes(
        SagaPostgresMergeCommandBatch batch,
        INpOnWrapperResult result,
        IReadOnlyList<ISagaFieldPlugin>? plugins)
    {
        if (result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rawRows)
            return [];

        int fixedColCount = 8; // __ord, __entity_key, __existed, __has_upsert, __is_insert, __pre_ver, __post_ver, __occ_guard
        int projCount = batch.ProjectedColumns.Count;
        var outcomes = new List<SagaMergeRowOutcome>(rawRows.Count);

        for (int r = 0; r < rawRows.Count; r++)
        {
            var row = rawRows[r];
            if (row.Length < fixedColCount + projCount * 2)
                continue;

            string entityKey = row[1]?.ToString() ?? string.Empty;
            bool existed = row[2] is bool exB && exB;
            bool hasUpsert = row[3] is bool huB && huB;
            bool isInsert = row[4] is bool insB && insB;
            long preVer = row[5] != null && row[5] != DBNull.Value ? Convert.ToInt64(row[5]) : 0L;
            long postVer = row[6] != null && row[6] != DBNull.Value ? Convert.ToInt64(row[6]) : (isInsert ? 1L : preVer);

            if (!hasUpsert)
            {
                outcomes.Add(new SagaMergeRowOutcome(
                    batch.Metadata.TableName,
                    entityKey,
                    EMergeClassification.NoOp,
                    FromVersion: existed ? preVer : 0L,
                    ToVersion: existed ? preVer : 0L,
                    Deltas: [],
                    ChangedFieldsJson: null,
                    OutboxWritten: false));
                continue;
            }

            if (isInsert)
            {
                var deltas = new List<SagaFieldDelta>(projCount);
                for (int c = 0; c < projCount; c++)
                {
                    string colName = batch.ProjectedColumns[c];
                    var desc = batch.Metadata.ColumnsByName[colName];
                    object? postVal = NormalizeDbCell(row[fixedColCount + projCount + c]);
                    if (postVal != null)
                    {
                        deltas.Add(new SagaFieldDelta(
                            colName,
                            OldValue: null,
                            NewValue: SagaMaskingHelper.ApplyMask(postVal, desc.MaskMode),
                            MaskMode: desc.MaskMode));
                    }
                }

                string? changedJson = SagaMaskingHelper.SerializeDeltasJson(deltas, plugins, batch.Metadata.ColumnsByName);
                outcomes.Add(new SagaMergeRowOutcome(
                    batch.Metadata.TableName,
                    entityKey,
                    EMergeClassification.Inserted,
                    FromVersion: 0L,
                    ToVersion: postVer,
                    Deltas: deltas,
                    ChangedFieldsJson: changedJson,
                    OutboxWritten: batch.EmitsOutbox));
            }
            else
            {
                var deltas = new List<SagaFieldDelta>();
                for (int c = 0; c < projCount; c++)
                {
                    string colName = batch.ProjectedColumns[c];
                    var desc = batch.Metadata.ColumnsByName[colName];
                    if (desc.IsPrimaryKey || desc.IsVersion || desc.IsIgnored)
                        continue;

                    object? preVal = NormalizeDbCell(row[fixedColCount + c]);
                    object? postVal = NormalizeDbCell(row[fixedColCount + projCount + c]);
                    if (AreDbValuesEqual(preVal, postVal))
                        continue;

                    deltas.Add(new SagaFieldDelta(
                        colName,
                        OldValue: SagaMaskingHelper.ApplyMask(preVal, desc.MaskMode),
                        NewValue: SagaMaskingHelper.ApplyMask(postVal, desc.MaskMode),
                        MaskMode: desc.MaskMode));
                }

                string? changedJson = SagaMaskingHelper.SerializeDeltasJson(deltas, plugins, batch.Metadata.ColumnsByName);
                outcomes.Add(new SagaMergeRowOutcome(
                    batch.Metadata.TableName,
                    entityKey,
                    EMergeClassification.Updated,
                    FromVersion: preVer,
                    ToVersion: postVer,
                    Deltas: deltas,
                    ChangedFieldsJson: changedJson,
                    OutboxWritten: batch.EmitsOutbox));
            }
        }

        return outcomes;
    }

    internal static void EnqueueAudits(
        SagaAuditChannel? auditChannel,
        IReadOnlyList<SagaMergeRowOutcome> outcomes,
        string actorId)
    {
        if (auditChannel == null || outcomes.Count == 0)
            return;

        for (int i = 0; i < outcomes.Count; i++)
        {
            var o = outcomes[i];
            if (o.Classification == EMergeClassification.NoOp)
                continue;

            Enum.TryParse<ESagaEntityType>(o.EntityType, ignoreCase: true, out var enumType);
            var audit = new SagaEntityAudit
            {
                SagaId = IndexerMode.CreateSagaId(),
                EntityType = enumType,
                EntityTypeName = o.EntityType,
                KeyHash = SagaKeyHasher.Hash64(o.EntityKey.AsSpan()),
                CompositeKey = o.EntityKey,
                OperationType = o.Classification,
                FromVersion = o.FromVersion,
                ToVersion = o.ToVersion,
                ActorId = actorId,
                ChangedFieldsJson = o.ChangedFieldsJson,
                CreatedAt = DateTime.UtcNow
            };
            SagaOptimisticConcurrencyExecutor.TryEnqueueAudit(auditChannel, audit);
        }
    }

    internal static async Task ThrowIfOccMismatchAsync(
        IPostgresFactoryWrapper repository,
        IReadOnlyList<SagaOccGuardDescriptor> guards,
        bool isSentinelError = false,
        int? sentinelOrdinal = null)
    {
        SagaOccGuardDescriptor? sentinelCandidate = null;
        long? sentinelProbedActual = null;
        if (sentinelOrdinal.HasValue)
        {
            sentinelCandidate = guards.FirstOrDefault(g => g.RowOrdinal == sentinelOrdinal.Value);
            if (sentinelCandidate == null && sentinelOrdinal.Value >= 0 && sentinelOrdinal.Value < guards.Count)
                sentinelCandidate = guards[sentinelOrdinal.Value];

            if (sentinelCandidate != null)
            {
                var (mismatch, actualVer, _) = await SagaOptimisticConcurrencyExecutor
                    .ProbeActualVersionAsync(repository, sentinelCandidate)
                    .ConfigureAwait(false);
                sentinelProbedActual = actualVer;
                if (mismatch)
                {
                    throw new SagaConcurrencyConflictException(
                        sentinelCandidate.EntityType,
                        sentinelCandidate.EntityKey,
                        sentinelCandidate.ExpectedVersion ?? 0L,
                        actualVer);
                }
            }
        }

        for (int i = 0; i < guards.Count; i++)
        {
            var g = guards[i];
            if (ReferenceEquals(g, sentinelCandidate))
                continue;

            var (mismatch, actualVer, _) = await SagaOptimisticConcurrencyExecutor
                .ProbeActualVersionAsync(repository, g)
                .ConfigureAwait(false);
            if (mismatch)
            {
                throw new SagaConcurrencyConflictException(
                    g.EntityType,
                    g.EntityKey,
                    g.ExpectedVersion ?? 0L,
                    actualVer);
            }
        }

        if (isSentinelError && guards.Count > 0)
        {
            var target = sentinelCandidate ?? guards[0];
            long? actualVer = sentinelProbedActual;
            if (!actualVer.HasValue)
            {
                var (_, probed, _) = await SagaOptimisticConcurrencyExecutor
                    .ProbeActualVersionAsync(repository, target)
                    .ConfigureAwait(false);
                actualVer = probed;
            }

            throw new SagaConcurrencyConflictException(
                target.EntityType,
                target.EntityKey,
                target.ExpectedVersion ?? 0L,
                actualVer);
        }
    }

    private static int? TryParseOccConflictOrdinal(string? errDetail)
    {
        if (string.IsNullOrEmpty(errDetail))
            return null;

        int idx = errDetail.IndexOf(SagaOptimisticConcurrencyExecutor.OccConflictSentinel, StringComparison.Ordinal);
        if (idx < 0)
            return null;

        int start = idx + SagaOptimisticConcurrencyExecutor.OccConflictSentinel.Length;
        int end = start;
        while (end < errDetail.Length && char.IsDigit(errDetail[end]))
            end++;

        return end > start && int.TryParse(errDetail.AsSpan(start, end - start), out int ordinal)
            ? ordinal
            : null;
    }

    private static object? NormalizeDbCell(object? cell) =>
        cell == null || cell == DBNull.Value ? null : cell;

    private static bool AreDbValuesEqual(object? left, object? right)
    {
        if (left == null && right == null) return true;
        if (left == null || right == null) return false;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb.AsSpan());
        if (left is DateTime ldt && right is DateTime rdt) return ldt.ToUniversalTime() == rdt.ToUniversalTime();
        if (left is DateTimeOffset ldto && right is DateTimeOffset rdto) return ldto.UtcDateTime == rdto.UtcDateTime;
        return Equals(left, right);
    }

    private static (object Value, NpgsqlDbType DbType) NormalizeParameter(object? rawVal, Type memberType)
    {
        NpgsqlDbType inferredType = MapClrTypeToNpgsqlDbType(memberType);
        if (rawVal == null || rawVal == DBNull.Value)
        {
            return (DBNull.Value, inferredType);
        }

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
