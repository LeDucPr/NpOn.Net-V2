using System.Globalization;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Results;
using DuckDB.NET.Data;

namespace Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;

public class DuckDbFactoryWrapper : BaseDbFactoryWrapper, IDuckDbFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.DuckDb,
        SupportsAcidOcc = true,
        SupportsReturningDelta = true,
        SupportsMultiDocAcidTransactions = true,
        SupportsAdvisoryLocks = false,
        SupportsTransactionalOutbox = true,
        MergeSemantics = ESagaMergeSemantics.StagingTransactionUpsert,
        DiagnosticReason = "DuckDB supports embedded ACID transactions, temp staging pre/post classification, and ON CONFLICT DO UPDATE."
    };

    public DuckDbFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.DuckDb;
        Factory = new DuckDbDriverFactory(
            option: new DuckDbConnectOptions().SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public DuckDbFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.DuckDb;
        if (connectOption is not DuckDbConnectOptions)
            throw new ArgumentException("connectOption must be a DuckDbConnectOptions");
        Factory = new DuckDbDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        var (commandText, parameters) = GetParams(list, ERepositoryAction.Add, isUseDefaultWhenNull);
        return await ExecuteAsync(new NpOnDbCommand(DbType, commandText, parameters)).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);
        return await ExecuteAsync(new NpOnDbCommand(DbType, commandText, parameters)).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, ERepositoryAction.Merge, isUseDefaultWhenNull);
        return await ExecuteAsync(new NpOnDbCommand(DbType, commandText, parameters)).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, ERepositoryAction.Delete);
        return await ExecuteAsync(new NpOnDbCommand(DbType, commandText, parameters)).ConfigureAwait(false);
    }

    public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
    {
        if (npOnExecuteCommand.ExecType == EExecType.ExecFunc)
        {
            return ExecuteFuncParams(npOnExecuteCommand.CommandText, npOnExecuteCommand.Parameters?.ToList());
        }
        return ExecuteAsync(npOnExecuteCommand.CommandText, npOnExecuteCommand.Parameters?.ToList() ?? []);
    }

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, actionType, isUseDefaultWhenNull);
        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        table.CheckBuildTableActionCommand(action, tableName);
        var tableWrapper = (INpOnTableWrapper)table;

        var (commandText, parameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToDuckDbParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToDuckDbParamsUpdate(tableName),
            ERepositoryAction.Merge => tableWrapper.ToDuckDbParamsMerge(tableName),
            ERepositoryAction.Delete => tableWrapper.ToDuckDbParamsDelete(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    private (string commandText, List<INpOnDbCommandParam> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        var list = domains.Cast<BaseDomain>().ToList();
        return actionType switch
        {
            ERepositoryAction.Add => list.ToDuckDbParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => list.ToDuckDbParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Merge => list.ToDuckDbParamsMerge(isUseDefaultWhenNull),
            ERepositoryAction.Delete => list.ToDuckDbParamsDelete(),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };
    }

    public async Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.RawData == null)
            throw new ArgumentException("Table must provide fast-path RawData for DuckDB BulkCopy.");

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        var rawData = table.RawData;
        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is DuckDbDriver duckDriver)
                return await duckDriver.BulkInsertAsync(cleanTable, rawData).ConfigureAwait(false);
            throw new InvalidOperationException("Connection is not a valid DuckDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        // DuckDBAppender writes strictly in physical table column order: do NOT prune columns.
        using var batch = BulkDomainRowExtractor.ExtractPooled(
            list,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is DuckDbDriver duckDriver)
                return await duckDriver.BulkInsertAsync(cleanTable, batch.Rows, batch.ColumnNames.Length).ConfigureAwait(false);
            throw new InvalidOperationException("Connection is not a valid DuckDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractPooled(
            list,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is DuckDbDriver duckDriver)
                return await duckDriver.BulkMergeAsync(cleanTable, batch.Rows, batch.ColumnNames.Length).ConfigureAwait(false);
            throw new InvalidOperationException("Connection is not a valid DuckDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    private sealed class ResultBox<T>(T value)
    {
        public T Value { get; } = value;
    }

    public async Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);
        cancellationToken.ThrowIfCancellationRequested();

        string sql = $"SELECT \"{versionColumn}\" FROM {cleanTable} WHERE \"{pkColumn}\" = $__ver_pk LIMIT 1;";
        using var result = await ExecuteAsync(sql, [new NpOnDbCommandParam("__ver_pk", pkValue)]).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rows)
            return null;

        object? raw = rows[0].Length > 0 ? SagaAdapterHelpers.NormalizeDbCell(rows[0][0]) : null;
        return raw == null ? null : Convert.ToInt64(raw, CultureInfo.InvariantCulture);
    }

    public async Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);
        cancellationToken.ThrowIfCancellationRequested();

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        var map = new Dictionary<Guid, long>(distinctIds.Length);
        if (distinctIds.Length == 0)
            return map;

        var parameters = new List<INpOnDbCommandParam>(distinctIds.Length);
        var inParams = new List<string>(distinctIds.Length);
        for (int i = 0; i < distinctIds.Length; i++)
        {
            string pName = $"__ver_pk_{i}";
            inParams.Add($"${pName}");
            parameters.Add(new NpOnDbCommandParam(pName, distinctIds[i]));
        }

        string sql = $"SELECT \"{pkColumn}\", \"{versionColumn}\" FROM {cleanTable} WHERE \"{pkColumn}\" IN ({string.Join(", ", inParams)});";
        using var result = await ExecuteAsync(sql, parameters).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rows)
            return map;

        foreach (var row in rows)
        {
            if (row.Length < 2 || row[0] == null || row[0] == DBNull.Value || row[1] == null || row[1] == DBNull.Value)
                continue;
            Guid id = row[0] is Guid g ? g : Guid.Parse(row[0]!.ToString()!);
            long ver = Convert.ToInt64(row[1], CultureInfo.InvariantCulture);
            map[id] = ver;
        }
        return map;
    }

    public IBaseNpOnDbCommand? BuildLockCommand(string lockKey)
    {
        SagaCapabilities.EnsureAdvisoryLockSupported("BuildLockCommand");
        return null;
    }

    public async Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.LockKeys.Count > 0)
            SagaCapabilities.EnsureAdvisoryLockSupported(request.TableName);

        if (request.Entities.Count == 0 && request.ExplicitOutboxItems.Count == 0)
            return new SagaMergeBatchResult();

        if (request.Entities.Count == 0)
        {
            int outboxOnly = await ExecuteSagaOutboxOnlyAsync(
                request.ExplicitOutboxItems, request.LockKeys, cancellationToken).ConfigureAwait(false);
            return new SagaMergeBatchResult { OutboxInsertedCount = outboxOnly };
        }

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(request.QualifiedTableName));
        SqlIdentifierValidator.EnsureValidIdentifier(request.PrimaryKeyColumn, nameof(request.PrimaryKeyColumn));
        if (!string.IsNullOrWhiteSpace(request.VersionColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(request.VersionColumn, nameof(request.VersionColumn));

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not DuckDbDriver duckDriver)
                throw new InvalidOperationException("Connection is not a valid DuckDB connection.");

            var res = await duckDriver.ExecuteInTransactionAsync(async (conn, tx, ct) =>
            {
                string stagingTable = $"_npon_saga_stg_{Guid.NewGuid():N}";
                int colCount = request.Columns.Count;
                string colList = string.Join(", ", request.Columns.Select(c => $"\"{c.ColumnName}\""));

                await using (var createCmd = conn.CreateCommand())
                {
                    createCmd.Transaction = tx;
                    createCmd.CommandText =
                        $"CREATE TEMP TABLE {stagingTable} AS SELECT {colList}, CAST(NULL AS BIGINT) AS __expected_ver, CAST(NULL AS VARCHAR) AS __entity_key FROM {cleanTable} WHERE 1 = 0;";
                    await createCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Stage all incoming rows into temp table inside transaction
                for (int r = 0; r < request.Entities.Count; r++)
                {
                    var e = request.Entities[r];
                    await using var stgIns = conn.CreateCommand();
                    stgIns.Transaction = tx;
                    var placeholders = new List<string>(colCount + 2);
                    for (int c = 0; c < colCount; c++)
                    {
                        string pName = $"c{c}";
                        placeholders.Add($"${pName}");
                        stgIns.Parameters.Add(new DuckDBParameter(pName, DuckDbUtils.ConvertToDuckDbParameterValue(e.ColumnValues[c])));
                    }
                    placeholders.Add("$exp_ver");
                    placeholders.Add("$ent_key");
                    stgIns.Parameters.Add(new DuckDBParameter("exp_ver", e.ExpectedVersion.HasValue ? e.ExpectedVersion.Value : DBNull.Value));
                    stgIns.Parameters.Add(new DuckDBParameter("ent_key", e.EntityKey));
                    stgIns.CommandText = $"INSERT INTO {stagingTable} VALUES ({string.Join(", ", placeholders)});";
                    await stgIns.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Pre-check via staging LEFT JOIN target
                var preExisting = new Dictionary<string, (long PreVer, object?[] PreVals)>(StringComparer.Ordinal);
                await using (var preCmd = conn.CreateCommand())
                {
                    preCmd.Transaction = tx;
                    string tCols = string.Join(", ", request.Columns.Select(c => $"t.\"{c.ColumnName}\""));
                    preCmd.CommandText =
                        $"SELECT s.__entity_key, {tCols} FROM {stagingTable} s INNER JOIN {cleanTable} t ON t.\"{request.PrimaryKeyColumn}\" = s.\"{request.PrimaryKeyColumn}\";";

                    await using var reader = await preCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    int verColIdx = -1;
                    for (int c = 0; c < colCount; c++)
                    {
                        if (request.Columns[c].IsVersion) { verColIdx = c; break; }
                    }

                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        string key = reader.GetString(0);
                        var vals = new object?[colCount];
                        for (int c = 0; c < colCount; c++)
                        {
                            vals[c] = reader.IsDBNull(1 + c) ? null : DuckDbUtils.NormalizeDuckDbValue(reader.GetValue(1 + c));
                        }
                        long preVer = verColIdx >= 0 && vals[verColIdx] != null
                            ? Convert.ToInt64(vals[verColIdx], CultureInfo.InvariantCulture)
                            : 0L;
                        preExisting[key] = (preVer, vals);
                    }
                }

                int insertedCount = 0;
                int updatedCount = 0;
                int noOpCount = 0;
                int outboxCount = 0;
                var audits = new List<SagaMergeAuditRecord>(request.Entities.Count);
                var autoOutboxItems = new List<SagaOutboxExplicitItem>();
                bool emitAutoOutbox = request.EmitOutbox && request.ExplicitOutboxItems.Count == 0;
                string eventPrefix = string.IsNullOrWhiteSpace(request.OutboxEventPrefix) ? request.TableName : request.OutboxEventPrefix!;
                bool occEnabled = request.UseOcc && request.HasNumericVersion;

                for (int r = 0; r < request.Entities.Count; r++)
                {
                    var entity = request.Entities[r];
                    if (preExisting.TryGetValue(entity.EntityKey, out var pre))
                    {
                        if (occEnabled && entity.ExpectedVersion.HasValue && pre.PreVer != entity.ExpectedVersion.Value)
                        {
                            throw new SagaAdapterConflictException(
                                request.TableName, entity.EntityKey, entity.ExpectedVersion.Value, pre.PreVer);
                        }

                        var setClauses = new List<string>(colCount);
                        var updParams = new List<DuckDBParameter>(colCount + 1);
                        var deltas = new List<SagaMergeDeltaField>(colCount);

                        for (int c = 0; c < colCount; c++)
                        {
                            var spec = request.Columns[c];
                            if (spec.IsPrimaryKey || spec.IsVersion || spec.MergeRule == ESagaMergeRule.ImmutableOnUpdate)
                                continue;

                            object? preVal = SagaAdapterHelpers.NormalizeDbCell(pre.PreVals[c]);
                            object? incomingVal = SagaAdapterHelpers.NormalizeDbCell(entity.ColumnValues[c]);
                            if (!request.IsUseDefaultWhenNull && incomingVal == null && spec.MergeRule == ESagaMergeRule.Overwrite)
                                continue;

                            object? postVal = SagaAdapterHelpers.ComputeMergedFieldValue(
                                spec.MergeRule, preVal, incomingVal, spec.MemberType);

                            if (SagaAdapterHelpers.AreValuesEqual(preVal, postVal))
                                continue;

                            if (!spec.IsIgnored)
                            {
                                deltas.Add(new SagaMergeDeltaField(
                                    spec.ColumnName,
                                    SagaAdapterHelpers.ApplyMask(preVal, spec.MaskMode),
                                    SagaAdapterHelpers.ApplyMask(postVal, spec.MaskMode),
                                    spec.MaskMode));
                            }

                            string pName = $"u_{c}";
                            setClauses.Add($"\"{spec.ColumnName}\" = ${pName}");
                            updParams.Add(new DuckDBParameter(pName, DuckDbUtils.ConvertToDuckDbParameterValue(postVal)));
                        }

                        if (setClauses.Count == 0)
                        {
                            noOpCount++;
                            audits.Add(new SagaMergeAuditRecord(
                                request.TableName, entity.EntityKey, EMergeClassification.NoOp,
                                pre.PreVer, pre.PreVer, [], null, false));
                            continue;
                        }

                        long postVer = request.HasNumericVersion ? pre.PreVer + 1 : 1L;
                        if (request.HasNumericVersion)
                            setClauses.Add($"\"{request.VersionColumn}\" = \"{request.VersionColumn}\" + 1");

                        await using (var updCmd = conn.CreateCommand())
                        {
                            updCmd.Transaction = tx;
                            updParams.Add(new DuckDBParameter("pk", DuckDbUtils.ConvertToDuckDbParameterValue(entity.PrimaryKeyValue)));
                            string where = $"\"{request.PrimaryKeyColumn}\" = $pk";
                            if (occEnabled && entity.ExpectedVersion.HasValue)
                            {
                                where += $" AND \"{request.VersionColumn}\" = $exp_ver";
                                updParams.Add(new DuckDBParameter("exp_ver", entity.ExpectedVersion.Value));
                            }
                            updCmd.CommandText = $"UPDATE {cleanTable} SET {string.Join(", ", setClauses)} WHERE {where};";
                            foreach (var p in updParams) updCmd.Parameters.Add(p);

                            int affected = await updCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                            if (affected == 0 && occEnabled && entity.ExpectedVersion.HasValue)
                            {
                                throw new SagaAdapterConflictException(
                                    request.TableName, entity.EntityKey, entity.ExpectedVersion.Value, pre.PreVer);
                            }
                        }

                        updatedCount++;
                        if (emitAutoOutbox)
                        {
                            autoOutboxItems.Add(new SagaOutboxExplicitItem(
                                entity.SagaId,
                                request.TableName,
                                entity.EntityKey,
                                entity.KeyHash,
                                pre.PreVer,
                                postVer,
                                postVer,
                                $"{eventPrefix}:Updated",
                                JsonMode.ToJson(new { entity_key = entity.EntityKey, is_insert = false })));
                        }

                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, entity.EntityKey, EMergeClassification.Updated,
                            pre.PreVer, postVer, deltas, SagaAdapterHelpers.SerializeDeltasJson(deltas), emitAutoOutbox));
                    }
                    else
                    {
                        var insCols = new List<string>(colCount);
                        var insPlaceholders = new List<string>(colCount);
                        var insParams = new List<DuckDBParameter>(colCount);
                        var deltas = new List<SagaMergeDeltaField>(colCount);
                        long postVer = 1L;

                        for (int c = 0; c < colCount; c++)
                        {
                            var spec = request.Columns[c];
                            object? val = SagaAdapterHelpers.NormalizeDbCell(entity.ColumnValues[c]);
                            if (spec.IsVersion && request.HasNumericVersion)
                            {
                                long v = val != null ? Convert.ToInt64(val, CultureInfo.InvariantCulture) : 0L;
                                postVer = v > 0 ? v : 1L;
                                val = postVer;
                            }
                            else if (val == null && !request.IsUseDefaultWhenNull && !spec.IsPrimaryKey)
                            {
                                continue;
                            }

                            insCols.Add($"\"{spec.ColumnName}\"");
                            string pName = $"i_{c}";
                            insPlaceholders.Add($"${pName}");
                            insParams.Add(new DuckDBParameter(pName, DuckDbUtils.ConvertToDuckDbParameterValue(val)));

                            if (!spec.IsIgnored && val != null)
                            {
                                deltas.Add(new SagaMergeDeltaField(
                                    spec.ColumnName, null, SagaAdapterHelpers.ApplyMask(val, spec.MaskMode), spec.MaskMode));
                            }
                        }

                        await using (var insCmd = conn.CreateCommand())
                        {
                            insCmd.Transaction = tx;
                            insCmd.CommandText =
                                $"INSERT INTO {cleanTable} ({string.Join(", ", insCols)}) VALUES ({string.Join(", ", insPlaceholders)});";
                            foreach (var p in insParams) insCmd.Parameters.Add(p);
                            await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }

                        insertedCount++;
                        if (emitAutoOutbox)
                        {
                            autoOutboxItems.Add(new SagaOutboxExplicitItem(
                                entity.SagaId,
                                request.TableName,
                                entity.EntityKey,
                                entity.KeyHash,
                                0L,
                                postVer,
                                postVer,
                                $"{eventPrefix}:Inserted",
                                JsonMode.ToJson(new { entity_key = entity.EntityKey, is_insert = true })));
                        }

                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, entity.EntityKey, EMergeClassification.Inserted,
                            0L, postVer, deltas, SagaAdapterHelpers.SerializeDeltasJson(deltas), emitAutoOutbox));
                    }
                }

                await using (var dropCmd = conn.CreateCommand())
                {
                    dropCmd.Transaction = tx;
                    dropCmd.CommandText = $"DROP TABLE IF EXISTS {stagingTable};";
                    await dropCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (request.EmitOutbox)
                {
                    var outboxToWrite = request.ExplicitOutboxItems.Count > 0
                        ? request.ExplicitOutboxItems
                        : autoOutboxItems;

                    foreach (var item in outboxToWrite)
                    {
                        await InsertDuckDbOutboxRowAsync(conn, tx, item, ct).ConfigureAwait(false);
                        outboxCount++;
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
            }, cancellationToken).ConfigureAwait(false);

            return new ResultBox<SagaMergeBatchResult>(res);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    public async Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outboxItems);
        if (lockKeys is { Count: > 0 })
            SagaCapabilities.EnsureAdvisoryLockSupported("ExecuteSagaOutboxOnlyAsync");
        if (outboxItems.Count == 0)
            return 0;

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not DuckDbDriver duckDriver)
                throw new InvalidOperationException("Connection is not a valid DuckDB connection.");

            int inserted = await duckDriver.ExecuteInTransactionAsync(async (conn, tx, ct) =>
            {
                foreach (var item in outboxItems)
                    await InsertDuckDbOutboxRowAsync(conn, tx, item, ct).ConfigureAwait(false);
                return outboxItems.Count;
            }, cancellationToken).ConfigureAwait(false);

            return new ResultBox<int>(inserted);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private static async Task InsertDuckDbOutboxRowAsync(
        DuckDBConnection conn,
        DuckDBTransaction tx,
        SagaOutboxExplicitItem item,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO saga_outbox (
                saga_id, entity_type, key_hash, entity_key,
                pre_version, post_version, sequence_number,
                event_type, payload_json, status
            )
            VALUES (
                $saga_id, $entity_type, $key_hash, $entity_key,
                $pre_version, $post_version, $sequence_number,
                $event_type, $payload_json, $status
            );
            """;

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.Add(new DuckDBParameter("saga_id", item.SagaId == Guid.Empty ? Guid.CreateVersion7() : item.SagaId));
        cmd.Parameters.Add(new DuckDBParameter("entity_type", string.IsNullOrWhiteSpace(item.EntityType) ? "unknown" : item.EntityType));
        cmd.Parameters.Add(new DuckDBParameter("key_hash", item.KeyHash));
        cmd.Parameters.Add(new DuckDBParameter("entity_key", item.EntityKey ?? string.Empty));
        cmd.Parameters.Add(new DuckDBParameter("pre_version", item.PreVersion));
        cmd.Parameters.Add(new DuckDBParameter("post_version", item.PostVersion));
        cmd.Parameters.Add(new DuckDBParameter("sequence_number", item.SequenceNumber));
        cmd.Parameters.Add(new DuckDBParameter("event_type", item.EventType));
        cmd.Parameters.Add(new DuckDBParameter("payload_json", string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson));
        cmd.Parameters.Add(new DuckDBParameter("status", "NEW"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
