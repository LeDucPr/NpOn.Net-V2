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
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory.FactoryResults;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Results;
using MySqlConnector;

namespace Common.Infrastructures.DbFactories.NpOn.MySqlFactory;

public class MySqlFactoryWrapper : BaseDbFactoryWrapper, IMySqlFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.MySql,
        SupportsAcidOcc = true,
        SupportsReturningDelta = false,
        SupportsMultiDocAcidTransactions = true,
        SupportsAdvisoryLocks = true,
        SupportsTransactionalOutbox = true,
        MergeSemantics = ESagaMergeSemantics.ConditionalUpsertWithPreRead,
        DiagnosticReason = "MySQL 8+/9+ supports InnoDB ACID transactions, SELECT ... FOR UPDATE pre-reads, conditional OCC updates, and MySqlBulkCopy."
    };
    public MySqlFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.MySql;
        Factory = new MySqlDriverFactory(
            option: new MySqlConnectOption()
                .SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public MySqlFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.MySql;
        if (connectOption is not MySqlConnectOption)
            throw new ArgumentException("connectOption must be a MySqlConnectOption");
        Factory = new MySqlDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }


    // #region override
    //
    // public Task<INpOnWrapperResult?> ExecuteAsync(INpOnDbCommand dbCommand)
    //     => ExecuteAsync(dbCommand);
    //
    // public Task<INpOnWrapperResult?> ExecuteAsync(string queryString)
    //     => ExecuteAsync(queryString);
    //
    // public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<NpOnDbCommandParam> parameters)
    //     => ExecuteAsync(queryString, parameters);
    //
    // public Task<INpOnWrapperResult?> ExecuteFuncParams<TEnumDbType>(string funcName,
    //     List<INpOnDbCommandParam<TEnumDbType>>? parameters) where TEnumDbType : Enum
    //     => ExecuteFuncParams(funcName, parameters);
    //
    // #endregion override


    #region Implement

    private const int BulkCopyAutoThreshold = 10;

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            var bulkResult = await BulkCopy(list, isUseDefaultWhenNull).ConfigureAwait(false);
            if (bulkResult?.Status == true)
                return bulkResult;
        }

        (string commandText, List<INpOnDbCommandParam> npgsqlParameters) =
            GetParams(list, ERepositoryAction.Add, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, npgsqlParameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> npgsqlParameters) =
            GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, npgsqlParameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            var bulkResult = await BulkMerge(list, isUseDefaultWhenNull).ConfigureAwait(false);
            if (bulkResult?.Status == true)
                return bulkResult;
        }

        (string commandText, List<INpOnDbCommandParam> npgsqlParameters) =
            GetParams(list, ERepositoryAction.Merge, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, npgsqlParameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> npgsqlParameters) = GetParams(domains, ERepositoryAction.Delete);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, npgsqlParameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    private (string commandText, List<INpOnDbCommandParam> npgsqlParameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, IEnumerable<MySqlParameter> npgsqlParameters) = actionType switch
        {
            ERepositoryAction.Add => domains.Cast<BaseDomain>().ToList()
                .ToMySqlParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => domains.Cast<BaseDomain>().ToList()
                .ToMySqlParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => domains.Cast<BaseDomain>().ToList()
                .ToMySqlParamsDelete(isUseDefaultWhenNull),
            ERepositoryAction.Merge => domains.Cast<BaseDomain>().ToList()
                .ToMySqlParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };

        List<INpOnDbCommandParam> parameters = npgsqlParameters
            .Select(p => new NpOnDbCommandParam<MySqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.MySqlDbType
            })
            .Cast<INpOnDbCommandParam>()
            .ToList();
        return (commandText, parameters);
    }

    /// <summary>
    /// Implements the specific Execute method for PostgreSQL commands.
    /// </summary>
    public override Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnRepositoryCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnRepositoryCommand);
        if (npOnRepositoryCommand.ExecType == EExecType.ExecFunc)
        {
            var typedParameters =
                npOnRepositoryCommand.Parameters?.OfType<INpOnDbCommandParam /*<MySqlDbType>*/>().ToList();
            INpOnDbExecFuncCommand funcCommand =
                new NpOnDbExecFuncCommand(DbType, npOnRepositoryCommand.CommandText, typedParameters)
                    .WithQueryAccessMode(npOnRepositoryCommand.AccessMode);
            return ExecuteAsync(funcCommand);
        }

        INpOnDbCommand sqlCommand =
            new NpOnDbCommand(DbType, npOnRepositoryCommand.CommandText, npOnRepositoryCommand.Parameters?.ToList() ?? [])
                .WithQueryAccessMode(npOnRepositoryCommand.AccessMode);
        return ExecuteAsync(sqlCommand);
    }

    #endregion Implement

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> npgsqlParameters) =
            GetParams(domains, actionType, isUseDefaultWhenNull);
        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, npgsqlParameters);
        return dbCommand;
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        table.CheckBuildTableActionCommand(action, tableName);
        
        var tableWrapper = (INpOnTableWrapper)table;
        
        (string commandText, List<MySqlParameter> npgsqlParameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToMySqlParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToMySqlParamsUpdate(tableName),
            ERepositoryAction.Merge => tableWrapper.ToMySqlParamsMerge(tableName),
            ERepositoryAction.Delete => tableWrapper.ToMySqlParamsDelete(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        var parameters = npgsqlParameters
            .Select(p => new NpOnDbCommandParam<MySqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.MySqlDbType
            })
            .Cast<INpOnDbCommandParam>()
            .ToList();

        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    public async Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
    {
        if (table.NameToIndexMap == null || table.RawData == null)
            throw new ArgumentException("Table must provide fast-path NameToIndexMap and RawData for BulkCopy.");

        var columns = table.NameToIndexMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var rawData = table.RawData;

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is MySqlDriver mysqlDriver)
            {
                return await mysqlDriver.BulkCopyAsync(tableName, columns, rawData).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MySQL connection.");
        });
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is MySqlDriver mysqlDriver)
            {
                return await mysqlDriver.BulkCopyAsync(batch.TableName, batch.ColumnNames, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MySQL connection.");
        });
    }

    public async Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is MySqlDriver mysqlDriver)
            {
                return await mysqlDriver.BulkMergeAsync(batch.TableName, batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MySQL connection.");
        });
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
        string tableRef = FormatMySqlQualifiedTable(qualifiedTable);
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);
        cancellationToken.ThrowIfCancellationRequested();

        string sql = $"SELECT `{versionColumn}` FROM {tableRef} WHERE `{pkColumn}` = @__ver_pk LIMIT 1;";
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
        string tableRef = FormatMySqlQualifiedTable(qualifiedTable);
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
            inParams.Add($"@{pName}");
            parameters.Add(new NpOnDbCommandParam(pName, distinctIds[i]));
        }

        string sql = $"SELECT `{pkColumn}`, `{versionColumn}` FROM {tableRef} WHERE `{pkColumn}` IN ({string.Join(", ", inParams)});";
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
        if (string.IsNullOrWhiteSpace(lockKey))
            throw new ArgumentException("Advisory lock key cannot be null or whitespace.", nameof(lockKey));

        return new NpOnDbCommand(
            EDb.MySql,
            "SELECT GET_LOCK(@__saga_lock_key, 10);",
            [new NpOnDbCommandParam<MySqlDbType>("__saga_lock_key", lockKey, MySqlDbType.VarChar)]);
    }

    public async Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Entities.Count == 0 && request.ExplicitOutboxItems.Count == 0)
            return new SagaMergeBatchResult();

        if (request.Entities.Count == 0)
        {
            int outboxOnly = await ExecuteSagaOutboxOnlyAsync(
                request.ExplicitOutboxItems, request.LockKeys, cancellationToken).ConfigureAwait(false);
            return new SagaMergeBatchResult { OutboxInsertedCount = outboxOnly };
        }

        string tableRef = FormatMySqlQualifiedTable(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidIdentifier(request.PrimaryKeyColumn, nameof(request.PrimaryKeyColumn));
        if (!string.IsNullOrWhiteSpace(request.VersionColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(request.VersionColumn, nameof(request.VersionColumn));

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MySqlDriver mysqlDriver)
                throw new InvalidOperationException("Connection is not a valid MySQL connection.");

            const int maxDeadlockAttempts = 3;
            var acquiredLocks = new List<string>();
            try
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        var res = await mysqlDriver.ExecuteInTransactionAsync(async (conn, tx, ct) =>
                        {
                            foreach (string key in request.LockKeys
                                         .Where(k => !string.IsNullOrWhiteSpace(k))
                                         .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                                         .ThenBy(k => k, StringComparer.Ordinal))
                            {
                                await using var lockCmd = conn.CreateCommand();
                                lockCmd.Transaction = tx;
                                lockCmd.CommandText = "SELECT GET_LOCK(@__lock, 10);";
                                lockCmd.Parameters.AddWithValue("@__lock", key);
                                object? lockRes = await lockCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                                if (lockRes == null || lockRes == DBNull.Value || Convert.ToInt32(lockRes, CultureInfo.InvariantCulture) != 1)
                                    throw new TimeoutException($"Failed to acquire MySQL GET_LOCK for key '{key}'.");
                                acquiredLocks.Add(key);
                            }

                            int colCount = request.Columns.Count;
                            var selectCols = string.Join(", ", request.Columns.Select(c => $"`{c.ColumnName}`"));

                            int insertedCount = 0;
                            int updatedCount = 0;
                            int noOpCount = 0;
                            int outboxCount = 0;
                            var audits = new List<SagaMergeAuditRecord>(request.Entities.Count);
                            var autoOutboxItems = new List<SagaOutboxExplicitItem>();
                            bool emitAutoOutbox = request.EmitOutbox && request.ExplicitOutboxItems.Count == 0;
                            string eventPrefix = string.IsNullOrWhiteSpace(request.OutboxEventPrefix) ? request.TableName : request.OutboxEventPrefix!;
                            bool occEnabled = request.UseOcc && request.HasNumericVersion;

                            int verColIdx = -1;
                            for (int c = 0; c < colCount; c++)
                            {
                                if (request.Columns[c].IsVersion)
                                {
                                    verColIdx = c;
                                    break;
                                }
                            }

                            for (int r = 0; r < request.Entities.Count; r++)
                            {
                                var entity = request.Entities[r];
                                var existingVals = new object?[colCount];
                                var (pkNorm, _) = MySqlUtils.NormalizeForMySqlConnector(entity.PrimaryKeyValue);

                                async Task<bool> TryReadForUpdateAsync()
                                {
                                    await using var selCmd = conn.CreateCommand();
                                    selCmd.Transaction = tx;
                                    selCmd.CommandText = $"SELECT {selectCols} FROM {tableRef} WHERE `{request.PrimaryKeyColumn}` = @__pk FOR UPDATE;";
                                    selCmd.Parameters.AddWithValue("@__pk", pkNorm ?? DBNull.Value);

                                    await using var reader = await selCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                                        return false;

                                    for (int c = 0; c < colCount; c++)
                                    {
                                        existingVals[c] = reader.IsDBNull(c) ? null : reader.GetValue(c);
                                    }
                                    return true;
                                }

                                async Task ExecuteExistingRowUpdateAsync()
                                {
                                    long existingVer = verColIdx >= 0 && existingVals[verColIdx] != null
                                        ? Convert.ToInt64(existingVals[verColIdx], CultureInfo.InvariantCulture)
                                        : 0L;

                                    if (occEnabled && entity.ExpectedVersion.HasValue && existingVer != entity.ExpectedVersion.Value)
                                    {
                                        throw new SagaAdapterConflictException(
                                            request.TableName, entity.EntityKey, entity.ExpectedVersion.Value, existingVer);
                                    }

                                    var setClauses = new List<string>(colCount);
                                    var updateParams = new List<MySqlParameter>(colCount + 2);
                                    var deltas = new List<SagaMergeDeltaField>(colCount);

                                    for (int c = 0; c < colCount; c++)
                                    {
                                        var spec = request.Columns[c];
                                        if (spec.IsPrimaryKey || spec.IsVersion)
                                            continue;

                                        if (spec.MergeRule == ESagaMergeRule.ImmutableOnUpdate)
                                            continue;

                                        object? preVal = SagaAdapterHelpers.NormalizeDbCell(existingVals[c]);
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

                                        string pName = $"@__u_{c}";
                                        setClauses.Add($"`{spec.ColumnName}` = {pName}");
                                        var (normVal, normType) = MySqlUtils.NormalizeForMySqlConnector(postVal);
                                        var mp = new MySqlParameter(pName, normVal ?? DBNull.Value);
                                        if (normType != MySqlDbType.VarChar) mp.MySqlDbType = normType;
                                        updateParams.Add(mp);
                                    }

                                    if (setClauses.Count == 0)
                                    {
                                        noOpCount++;
                                        audits.Add(new SagaMergeAuditRecord(
                                            request.TableName, entity.EntityKey, EMergeClassification.NoOp,
                                            existingVer, existingVer, [], null, false));
                                        return;
                                    }

                                    long postVer = request.HasNumericVersion ? existingVer + 1 : 1L;
                                    if (request.HasNumericVersion)
                                        setClauses.Add($"`{request.VersionColumn}` = `{request.VersionColumn}` + 1");

                                    await using (var updCmd = conn.CreateCommand())
                                    {
                                        updCmd.Transaction = tx;
                                        updateParams.Add(new MySqlParameter("@__pk", pkNorm ?? DBNull.Value));

                                        string whereClause = $"`{request.PrimaryKeyColumn}` = @__pk";
                                        if (occEnabled && entity.ExpectedVersion.HasValue)
                                        {
                                            whereClause += $" AND `{request.VersionColumn}` = @__exp_ver";
                                            updateParams.Add(new MySqlParameter("@__exp_ver", entity.ExpectedVersion.Value));
                                        }

                                        updCmd.CommandText = $"UPDATE {tableRef} SET {string.Join(", ", setClauses)} WHERE {whereClause};";
                                        updCmd.Parameters.AddRange(updateParams.ToArray());

                                        int affected = await updCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                                        if (affected == 0 && occEnabled && entity.ExpectedVersion.HasValue)
                                        {
                                            throw new SagaAdapterConflictException(
                                                request.TableName, entity.EntityKey, entity.ExpectedVersion.Value, existingVer);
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
                                            existingVer,
                                            postVer,
                                            postVer,
                                            $"{eventPrefix}:Updated",
                                            JsonMode.ToJson(new { entity_key = entity.EntityKey, is_insert = false })));
                                    }

                                    audits.Add(new SagaMergeAuditRecord(
                                        request.TableName, entity.EntityKey, EMergeClassification.Updated,
                                        existingVer, postVer, deltas, SagaAdapterHelpers.SerializeDeltasJson(deltas), emitAutoOutbox));
                                }

                                // Check existence without FOR UPDATE first so missing PKs never acquire InnoDB gap locks in REPEATABLE READ.
                                bool existed;
                                await using (var probeCmd = conn.CreateCommand())
                                {
                                    probeCmd.Transaction = tx;
                                    probeCmd.CommandText = $"SELECT 1 FROM {tableRef} WHERE `{request.PrimaryKeyColumn}` = @__pk LIMIT 1;";
                                    probeCmd.Parameters.AddWithValue("@__pk", pkNorm ?? DBNull.Value);
                                    object? found = await probeCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                                    existed = found != null && found != DBNull.Value;
                                }

                                if (existed)
                                {
                                    existed = await TryReadForUpdateAsync().ConfigureAwait(false);
                                }

                                if (existed)
                                {
                                    await ExecuteExistingRowUpdateAsync().ConfigureAwait(false);
                                }
                                else
                                {
                                    // INSERT new row
                                    var insertCols = new List<string>(colCount);
                                    var insertVals = new List<string>(colCount);
                                    var insertParams = new List<MySqlParameter>(colCount);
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

                                        insertCols.Add($"`{spec.ColumnName}`");
                                        string pName = $"@__i_{c}";
                                        insertVals.Add(pName);
                                        var (normVal, normType) = MySqlUtils.NormalizeForMySqlConnector(val);
                                        var mp = new MySqlParameter(pName, normVal ?? DBNull.Value);
                                        if (normType != MySqlDbType.VarChar) mp.MySqlDbType = normType;
                                        insertParams.Add(mp);

                                        if (!spec.IsIgnored && val != null)
                                        {
                                            deltas.Add(new SagaMergeDeltaField(
                                                spec.ColumnName,
                                                null,
                                                SagaAdapterHelpers.ApplyMask(val, spec.MaskMode),
                                                spec.MaskMode));
                                        }
                                    }

                                    bool inserted = false;
                                    try
                                    {
                                        await using var insCmd = conn.CreateCommand();
                                        insCmd.Transaction = tx;
                                        insCmd.CommandText = $"INSERT INTO {tableRef} ({string.Join(", ", insertCols)}) VALUES ({string.Join(", ", insertVals)});";
                                        insCmd.Parameters.AddRange(insertParams.ToArray());
                                        await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                                        inserted = true;
                                    }
                                    catch (MySqlException mex) when (mex.Number == 1062)
                                    {
                                        if (occEnabled)
                                        {
                                            long? actualVer = null;
                                            if (request.HasNumericVersion && !string.IsNullOrWhiteSpace(request.VersionColumn))
                                            {
                                                await using var verCmd = conn.CreateCommand();
                                                verCmd.Transaction = tx;
                                                verCmd.CommandText = $"SELECT `{request.VersionColumn}` FROM {tableRef} WHERE `{request.PrimaryKeyColumn}` = @__pk LIMIT 1 FOR UPDATE;";
                                                verCmd.Parameters.AddWithValue("@__pk", pkNorm ?? DBNull.Value);
                                                object? rawVer = await verCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                                                if (rawVer != null && rawVer != DBNull.Value)
                                                    actualVer = Convert.ToInt64(rawVer, CultureInfo.InvariantCulture);
                                            }

                                            throw new SagaAdapterConflictException(
                                                request.TableName, entity.EntityKey, entity.ExpectedVersion ?? 0L, actualVer, mex);
                                        }

                                        if (await TryReadForUpdateAsync().ConfigureAwait(false))
                                        {
                                            await ExecuteExistingRowUpdateAsync().ConfigureAwait(false);
                                        }
                                        else
                                        {
                                            throw new SagaAdapterConflictException(
                                                request.TableName, entity.EntityKey, entity.ExpectedVersion ?? 0L, null, mex);
                                        }
                                    }

                                    if (inserted)
                                    {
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
                            }

                            if (request.EmitOutbox)
                            {
                                var outboxToWrite = request.ExplicitOutboxItems.Count > 0
                                    ? request.ExplicitOutboxItems
                                    : autoOutboxItems;

                                foreach (var item in outboxToWrite)
                                {
                                    await InsertMySqlOutboxRowAsync(conn, tx, item, ct).ConfigureAwait(false);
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
                    }
                    catch (MySqlException mex) when (mex.Number == 1213 && attempt < maxDeadlockAttempts && !cancellationToken.IsCancellationRequested)
                    {
                        if (acquiredLocks.Count > 0)
                        {
                            await mysqlDriver.ReleaseAdvisoryLocksAsync(acquiredLocks, CancellationToken.None).ConfigureAwait(false);
                            acquiredLocks.Clear();
                        }
                        await Task.Delay(Random.Shared.Next(5, 25), cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (acquiredLocks.Count > 0)
                {
                    await mysqlDriver.ReleaseAdvisoryLocksAsync(acquiredLocks, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    public async Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outboxItems);
        if (outboxItems.Count == 0)
            return 0;

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MySqlDriver mysqlDriver)
                throw new InvalidOperationException("Connection is not a valid MySQL connection.");

            var acquiredLocks = new List<string>();
            try
            {
                int inserted = await mysqlDriver.ExecuteInTransactionAsync(async (conn, tx, ct) =>
                {
                    if (lockKeys is { Count: > 0 })
                    {
                        foreach (string key in lockKeys
                                     .Where(k => !string.IsNullOrWhiteSpace(k))
                                     .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                                     .ThenBy(k => k, StringComparer.Ordinal))
                        {
                            await using var lockCmd = conn.CreateCommand();
                            lockCmd.Transaction = tx;
                            lockCmd.CommandText = "SELECT GET_LOCK(@__lock, 10);";
                            lockCmd.Parameters.AddWithValue("@__lock", key);
                            object? lockRes = await lockCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                            if (lockRes == null || lockRes == DBNull.Value || Convert.ToInt32(lockRes, CultureInfo.InvariantCulture) != 1)
                                throw new TimeoutException($"Failed to acquire MySQL GET_LOCK for key '{key}'.");
                            acquiredLocks.Add(key);
                        }
                    }

                    foreach (var item in outboxItems)
                    {
                        await InsertMySqlOutboxRowAsync(conn, tx, item, ct).ConfigureAwait(false);
                    }
                    return outboxItems.Count;
                }, cancellationToken).ConfigureAwait(false);

                return new ResultBox<int>(inserted);
            }
            finally
            {
                if (acquiredLocks.Count > 0)
                {
                    await mysqlDriver.ReleaseAdvisoryLocksAsync(acquiredLocks, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private static async Task InsertMySqlOutboxRowAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        SagaOutboxExplicitItem item,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO `saga_outbox` (
                `saga_id`, `entity_type`, `key_hash`, `entity_key`,
                `pre_version`, `post_version`, `sequence_number`,
                `event_type`, `payload_json`, `status`
            )
            VALUES (
                @__outbox_saga_id, @__outbox_entity_type, @__outbox_key_hash, @__outbox_entity_key,
                @__outbox_pre_version, @__outbox_post_version, @__outbox_sequence_number,
                @__outbox_event_type, @__outbox_payload_json, @__outbox_status
            );
            """;

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@__outbox_saga_id", (item.SagaId == Guid.Empty ? Guid.CreateVersion7() : item.SagaId).ToString("D"));
        cmd.Parameters.AddWithValue("@__outbox_entity_type", string.IsNullOrWhiteSpace(item.EntityType) ? "unknown" : item.EntityType);
        cmd.Parameters.AddWithValue("@__outbox_key_hash", item.KeyHash);
        cmd.Parameters.AddWithValue("@__outbox_entity_key", item.EntityKey ?? string.Empty);
        cmd.Parameters.AddWithValue("@__outbox_pre_version", item.PreVersion);
        cmd.Parameters.AddWithValue("@__outbox_post_version", item.PostVersion);
        cmd.Parameters.AddWithValue("@__outbox_sequence_number", item.SequenceNumber);
        cmd.Parameters.AddWithValue("@__outbox_event_type", item.EventType);
        cmd.Parameters.AddWithValue("@__outbox_payload_json", string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson);
        cmd.Parameters.AddWithValue("@__outbox_status", "NEW");
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string FormatMySqlQualifiedTable(string qualifiedTable)
    {
        string stripped = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(stripped, nameof(qualifiedTable));
        int dot = stripped.IndexOf('.');
        if (dot > 0)
            return $"`{stripped[..dot]}`.`{stripped[(dot + 1)..]}`";
        return $"`{stripped}`";
    }
}