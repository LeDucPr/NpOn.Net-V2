using System.Data;
using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.Bulk;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory.FactoryResults;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Results;
using Microsoft.Data.SqlClient;

namespace Common.Infrastructures.DbFactories.NpOn.MssqlFactory;

public class MssqlFactoryWrapper : BaseDbFactoryWrapper, IMssqlFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.Mssql,
        SupportsAcidOcc = true,
        SupportsReturningDelta = true,
        SupportsMultiDocAcidTransactions = true,
        SupportsAdvisoryLocks = true,
        SupportsTransactionalOutbox = true,
        MergeSemantics = ESagaMergeSemantics.AtomicMergeOutput,
        DiagnosticReason = "MSSQL supports full ACID transactions, sp_getapplock, SqlBulkCopy staging, and MERGE ... OUTPUT $action, DELETED.*, INSERTED.*."
    };
    public MssqlFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Mssql;
        Factory = new MssqlDriverFactory(
            option: new MssqlConnectOption()
                .SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public MssqlFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Mssql;
        if (connectOption is not MssqlConnectOption)
            throw new ArgumentException("connectOption must be a MssqlConnectOption");
        Factory = new MssqlDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    #region Implement

    private const int BulkCopyAutoThreshold = 10;

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            return await BulkCopy(list, isUseDefaultWhenNull).ConfigureAwait(false);
        }

        (string commandText, List<SqlParameter> parameters) =
            GetParams(list, ERepositoryAction.Add, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        (string commandText, List<SqlParameter> parameters) =
            GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            var schema = BulkDomainRowExtractor.GetOrCompileSchema(list[0].GetType());
            if (schema.PrimaryKeyColumns.Length > 0)
            {
                return await BulkMerge(list, isUseDefaultWhenNull).ConfigureAwait(false);
            }
        }

        (string commandText, List<SqlParameter> parameters) =
            GetParams(list, ERepositoryAction.Merge, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        (string commandText, List<SqlParameter> parameters) = GetParams(domains, ERepositoryAction.Delete);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
        return await ExecuteAsync(dbCommand);
    }

    private (string commandText, List<SqlParameter> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        List<BaseDomain> list = domains.Cast<BaseDomain>().ToList();
        return actionType switch
        {
            ERepositoryAction.Add => list.ToMssqlParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => list.ToMssqlParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => list.ToMssqlParamsDelete(isUseDefaultWhenNull),
            ERepositoryAction.Merge => list.ToMssqlParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };
    }

    public override Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnRepositoryCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnRepositoryCommand);
        if (npOnRepositoryCommand.ExecType == EExecType.ExecFunc)
        {
            INpOnDbExecFuncCommand funcCommand =
                new NpOnDbExecFuncCommand(DbType, npOnRepositoryCommand.CommandText, npOnRepositoryCommand.Parameters?.ToList())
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
        (string commandText, List<SqlParameter> parameters) =
            GetParams(domains, actionType, isUseDefaultWhenNull);
        return new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        if (table is not INpOnTableWrapper tableWrapper)
            throw new ArgumentException("table must be an INpOnTableWrapper");

        (string commandText, List<SqlParameter> parameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToMssqlParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToMssqlParamsUpdate(tableName),
            ERepositoryAction.Delete => tableWrapper.ToMssqlParamsDelete(tableName),
            ERepositoryAction.Merge => tableWrapper.ToMssqlParamsMerge(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        return new NpOnDbCommand(DbType, commandText, parameters.Cast<INpOnDbCommandParam>().ToList());
    }

    public async Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
    {
        if (table.NameToIndexMap == null || table.RawData == null)
            throw new ArgumentException("Table must provide fast-path NameToIndexMap and RawData for BulkCopy.");

        var columns = table.NameToIndexMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var rawData = table.RawData;

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is MssqlDriver mssqlDriver)
            {
                return await mssqlDriver.BulkCopyAsync(tableName, columns, rawData).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MSSQL connection.");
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
            if (connection.Driver is MssqlDriver mssqlDriver)
            {
                return await mssqlDriver.BulkCopyAsync(batch.TableName, batch.ColumnNames, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MSSQL connection.");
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
            if (connection.Driver is MssqlDriver mssqlDriver)
            {
                return await mssqlDriver.BulkMergeAsync(batch.TableName, batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid MSSQL connection.");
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
        string bracketTable = FormatMssqlQualifiedTable(qualifiedTable);
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);
        cancellationToken.ThrowIfCancellationRequested();

        string sql = $"SELECT TOP 1 [{versionColumn}] FROM {bracketTable} WHERE [{pkColumn}] = @__ver_pk;";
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
        string bracketTable = FormatMssqlQualifiedTable(qualifiedTable);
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
            parameters.Add(new NpOnDbCommandParam<SqlDbType>(pName, distinctIds[i], SqlDbType.UniqueIdentifier));
        }

        string sql = $"SELECT [{pkColumn}], [{versionColumn}] FROM {bracketTable} WHERE [{pkColumn}] IN ({string.Join(", ", inParams)});";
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
            EDb.Mssql,
            "DECLARE @__lock_rc INT; EXEC @__lock_rc = sp_getapplock @Resource = @__saga_lock_res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @__lock_rc < 0 THROW 51000, 'MSSQL sp_getapplock failed.', 1;",
            [new NpOnDbCommandParam<SqlDbType>("__saga_lock_res", lockKey, SqlDbType.NVarChar)]);
    }

    public static string BuildSagaMergeOutputSql(
        SagaMergeExecutionRequest request,
        string stagingTable,
        out IReadOnlyList<int> activeColumnIndices,
        out IReadOnlyList<int> projectedColumnIndices)
    {
        string targetTable = FormatMssqlQualifiedTable(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidIdentifier(request.PrimaryKeyColumn, nameof(request.PrimaryKeyColumn));
        if (!string.IsNullOrWhiteSpace(request.VersionColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(request.VersionColumn, nameof(request.VersionColumn));

        var active = new List<int>(request.Columns.Count);
        var projected = new List<int>(request.Columns.Count);
        for (int c = 0; c < request.Columns.Count; c++)
        {
            var col = request.Columns[c];
            if (!col.IsIgnored)
                projected.Add(c);

            if (col.IsPrimaryKey || col.IsVersion || request.IsUseDefaultWhenNull ||
                col.MergeRule == ESagaMergeRule.PreserveExistingWhenNull)
            {
                active.Add(c);
                continue;
            }

            bool anyValue = false;
            for (int r = 0; r < request.Entities.Count; r++)
            {
                if (request.Entities[r].ColumnValues[c] != null)
                {
                    anyValue = true;
                    break;
                }
            }
            if (anyValue)
                active.Add(c);
        }

        activeColumnIndices = active;
        projectedColumnIndices = projected;

        string pkCol = $"[{request.PrimaryKeyColumn}]";
        string verCol = request.HasNumericVersion ? $"[{request.VersionColumn}]" : string.Empty;
        bool occEnabled = request.UseOcc && request.HasNumericVersion;

        var setClauses = new List<string>(active.Count);
        var changePredicates = new List<string>(active.Count);

        foreach (int idx in active)
        {
            var spec = request.Columns[idx];
            if (spec.IsPrimaryKey || spec.IsVersion)
                continue;

            string col = $"[{spec.ColumnName}]";
            switch (spec.MergeRule)
            {
                case ESagaMergeRule.ImmutableOnUpdate:
                    break;
                case ESagaMergeRule.PreserveExistingWhenNull:
                    setClauses.Add($"T.{col} = COALESCE(S.{col}, T.{col})");
                    if (!spec.IsIgnored)
                        changePredicates.Add($"(S.{col} IS NOT NULL AND (T.{col} <> S.{col} OR (T.{col} IS NULL AND S.{col} IS NOT NULL)))");
                    break;
                case ESagaMergeRule.IncrementOnUpdate:
                    setClauses.Add($"T.{col} = COALESCE(T.{col}, 0) + COALESCE(S.{col}, 0)");
                    if (!spec.IsIgnored)
                        changePredicates.Add($"(COALESCE(S.{col}, 0) <> 0)");
                    break;
                default:
                    setClauses.Add($"T.{col} = S.{col}");
                    if (!spec.IsIgnored)
                        changePredicates.Add($"(T.{col} <> S.{col} OR (T.{col} IS NULL AND S.{col} IS NOT NULL) OR (T.{col} IS NOT NULL AND S.{col} IS NULL))");
                    break;
            }
        }

        if (request.HasNumericVersion)
            setClauses.Add($"T.{verCol} = T.{verCol} + 1");

        var sql = new StringBuilder(1024);
        sql.Append("MERGE INTO ").Append(targetTable).Append(" AS T ");
        sql.Append("USING ").Append(stagingTable).Append(" AS S ");
        sql.Append("ON (T.").Append(pkCol).Append(" = S.").Append(pkCol).Append(") ");

        if (setClauses.Count > 0)
        {
            sql.Append("WHEN MATCHED");
            if (occEnabled)
                sql.Append(" AND (S.[__expected_ver] IS NULL OR T.").Append(verCol).Append(" = S.[__expected_ver])");
            if (changePredicates.Count > 0)
                sql.Append(" AND (").Append(string.Join(" OR ", changePredicates)).Append(')');
            sql.Append(" THEN UPDATE SET ").Append(string.Join(", ", setClauses)).Append(' ');
        }

        var insertCols = string.Join(", ", active.Select(i => $"[{request.Columns[i].ColumnName}]"));
        var insertVals = string.Join(", ", active.Select(i =>
        {
            var spec = request.Columns[i];
            if (spec.IsVersion && request.HasNumericVersion)
                return $"CASE WHEN S.[{spec.ColumnName}] IS NULL OR S.[{spec.ColumnName}] = 0 THEN 1 ELSE S.[{spec.ColumnName}] END";
            return $"S.[{spec.ColumnName}]";
        }));

        sql.Append("WHEN NOT MATCHED BY TARGET THEN INSERT (").Append(insertCols).Append(") VALUES (").Append(insertVals).Append(") ");
        sql.Append("OUTPUT $action AS [__action], S.[__entity_key], S.[__expected_ver], S.[__saga_id], S.[__key_hash]");
        if (request.HasNumericVersion)
            sql.Append(", DELETED.").Append(verCol).Append(" AS [__pre_ver], INSERTED.").Append(verCol).Append(" AS [__post_ver]");
        else
            sql.Append(", CAST(0 AS BIGINT) AS [__pre_ver], CAST(1 AS BIGINT) AS [__post_ver]");

        foreach (int idx in projected)
        {
            string cName = request.Columns[idx].ColumnName;
            sql.Append(", DELETED.[").Append(cName).Append("] AS [pre_").Append(cName).Append(']');
        }
        foreach (int idx in projected)
        {
            string cName = request.Columns[idx].ColumnName;
            sql.Append(", INSERTED.[").Append(cName).Append("] AS [post_").Append(cName).Append(']');
        }
        sql.Append(';');
        return sql.ToString();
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

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MssqlDriver mssqlDriver)
                throw new InvalidOperationException("Connection is not a valid MSSQL connection.");

            var res = await mssqlDriver.ExecuteInTransactionAsync(async (sqlConn, sqlTx, ct) =>
            {
                foreach (string key in request.LockKeys
                             .Where(k => !string.IsNullOrWhiteSpace(k))
                             .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                             .ThenBy(k => k, StringComparer.Ordinal))
                {
                    await using var lockCmd = sqlConn.CreateCommand();
                    lockCmd.Transaction = sqlTx;
                    lockCmd.CommandText = "DECLARE @__rc INT; EXEC @__rc = sp_getapplock @Resource = @__res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @__rc < 0 THROW 51000, 'MSSQL sp_getapplock failed.', 1;";
                    lockCmd.Parameters.Add(new SqlParameter("@__res", key));
                    await lockCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                string stagingTable = $"[#npon_stg_{Guid.NewGuid():N}]";
                string mergeSql = BuildSagaMergeOutputSql(request, stagingTable, out var activeIndices, out var projectedIndices);
                string targetTable = FormatMssqlQualifiedTable(request.QualifiedTableName);

                var stgCols = new List<string>(activeIndices.Count + 4);
                var stgSelect = new List<string>(activeIndices.Count + 4);
                foreach (int idx in activeIndices)
                {
                    string cName = request.Columns[idx].ColumnName;
                    stgCols.Add(cName);
                    stgSelect.Add($"[{cName}]");
                }
                stgSelect.Add("CAST(NULL AS BIGINT) AS [__expected_ver]");
                stgSelect.Add("CAST(NULL AS UNIQUEIDENTIFIER) AS [__saga_id]");
                stgSelect.Add("CAST(NULL AS NVARCHAR(128)) AS [__entity_key]");
                stgSelect.Add("CAST(NULL AS BIGINT) AS [__key_hash]");
                stgCols.Add("__expected_ver");
                stgCols.Add("__saga_id");
                stgCols.Add("__entity_key");
                stgCols.Add("__key_hash");

                await using (var createCmd = sqlConn.CreateCommand())
                {
                    createCmd.Transaction = sqlTx;
                    createCmd.CommandText = $"SELECT TOP 0 {string.Join(", ", stgSelect)} INTO {stagingTable} FROM {targetTable};";
                    await createCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                var stgRows = new object?[request.Entities.Count][];
                for (int r = 0; r < request.Entities.Count; r++)
                {
                    var e = request.Entities[r];
                    var row = new object?[stgCols.Count];
                    for (int i = 0; i < activeIndices.Count; i++)
                    {
                        var (normVal, _) = MssqlUtils.NormalizeForMssql(e.ColumnValues[activeIndices[i]]);
                        row[i] = normVal;
                    }
                    row[activeIndices.Count] = e.ExpectedVersion.HasValue ? e.ExpectedVersion.Value : DBNull.Value;
                    row[activeIndices.Count + 1] = e.SagaId;
                    row[activeIndices.Count + 2] = e.EntityKey;
                    row[activeIndices.Count + 3] = e.KeyHash;
                    stgRows[r] = row;
                }

                using (var bulkCopy = new SqlBulkCopy(sqlConn, SqlBulkCopyOptions.Default, sqlTx)
                {
                    DestinationTableName = stagingTable,
                    BatchSize = Math.Max(1, Math.Min(5_000, stgRows.Length)),
                    EnableStreaming = true,
                    BulkCopyTimeout = 120
                })
                {
                    foreach (string col in stgCols)
                        bulkCopy.ColumnMappings.Add(col, col);

                    using var reader = new ObjectArrayDataReader(stgCols, stgRows);
                    await bulkCopy.WriteToServerAsync(reader, ct).ConfigureAwait(false);
                }

                var outputByEntityKey = new Dictionary<string, (string Action, long PreVer, long PostVer, object?[] PreVals, object?[] PostVals)>(StringComparer.Ordinal);
                await using (var mergeCmd = sqlConn.CreateCommand())
                {
                    mergeCmd.Transaction = sqlTx;
                    mergeCmd.CommandTimeout = 120;
                    mergeCmd.CommandText = mergeSql;
                    await using var reader = await mergeCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    int projCount = projectedIndices.Count;
                    const int fixedCols = 7;

                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        string action = reader.GetString(0);
                        string entityKey = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                        long preVer = reader.IsDBNull(5) ? 0L : Convert.ToInt64(reader.GetValue(5), CultureInfo.InvariantCulture);
                        long postVer = reader.IsDBNull(6) ? 1L : Convert.ToInt64(reader.GetValue(6), CultureInfo.InvariantCulture);
                        var preVals = new object?[projCount];
                        var postVals = new object?[projCount];
                        for (int c = 0; c < projCount; c++)
                        {
                            preVals[c] = reader.IsDBNull(fixedCols + c) ? null : reader.GetValue(fixedCols + c);
                            postVals[c] = reader.IsDBNull(fixedCols + projCount + c) ? null : reader.GetValue(fixedCols + projCount + c);
                        }
                        outputByEntityKey[entityKey] = (action, preVer, postVer, preVals, postVals);
                    }
                }

                await using (var dropCmd = sqlConn.CreateCommand())
                {
                    dropCmd.Transaction = sqlTx;
                    dropCmd.CommandText = $"DROP TABLE IF EXISTS {stagingTable};";
                    await dropCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                int insertedCount = 0;
                int updatedCount = 0;
                int noOpCount = 0;
                int outboxCount = 0;
                var audits = new List<SagaMergeAuditRecord>(request.Entities.Count);
                var autoOutboxItems = new List<SagaOutboxExplicitItem>();
                bool emitAutoOutbox = request.EmitOutbox && request.ExplicitOutboxItems.Count == 0;
                string eventPrefix = string.IsNullOrWhiteSpace(request.OutboxEventPrefix) ? request.TableName : request.OutboxEventPrefix!;

                for (int r = 0; r < request.Entities.Count; r++)
                {
                    var e = request.Entities[r];
                    if (!outputByEntityKey.TryGetValue(e.EntityKey, out var outcome))
                    {
                        if (request.UseOcc && request.HasNumericVersion && e.ExpectedVersion.HasValue)
                        {
                            await using var chkCmd = sqlConn.CreateCommand();
                            chkCmd.Transaction = sqlTx;
                            chkCmd.CommandText = $"SELECT TOP 1 [{request.VersionColumn}] FROM {targetTable} WHERE [{request.PrimaryKeyColumn}] = @__pk;";
                            var (pkVal, pkSqlType) = MssqlUtils.NormalizeForMssql(e.PrimaryKeyValue);
                            var p = new SqlParameter("@__pk", pkVal ?? DBNull.Value);
                            if (pkSqlType != SqlDbType.Variant) p.SqlDbType = pkSqlType;
                            chkCmd.Parameters.Add(p);

                            object? actualObj = await chkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                            long? actualVer = actualObj != null && actualObj != DBNull.Value
                                ? Convert.ToInt64(actualObj, CultureInfo.InvariantCulture)
                                : null;

                            if (actualVer.HasValue && actualVer.Value != e.ExpectedVersion.Value)
                            {
                                throw new SagaAdapterConflictException(
                                    request.TableName, e.EntityKey, e.ExpectedVersion.Value, actualVer.Value);
                            }
                        }

                        noOpCount++;
                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, e.EntityKey, EMergeClassification.NoOp,
                            e.ExpectedVersion ?? 0L, e.ExpectedVersion ?? 0L, [], null, false));
                        continue;
                    }

                    bool isInsert = string.Equals(outcome.Action, "INSERT", StringComparison.OrdinalIgnoreCase);
                    var deltas = new List<SagaMergeDeltaField>(projectedIndices.Count);
                    for (int c = 0; c < projectedIndices.Count; c++)
                    {
                        var spec = request.Columns[projectedIndices[c]];
                        if (!isInsert && (spec.IsPrimaryKey || spec.IsVersion || spec.IsIgnored))
                            continue;

                        object? preVal = isInsert ? null : SagaAdapterHelpers.NormalizeDbCell(outcome.PreVals[c]);
                        object? postVal = SagaAdapterHelpers.NormalizeDbCell(outcome.PostVals[c]);
                        if (isInsert && postVal == null)
                            continue;
                        if (!isInsert && SagaAdapterHelpers.AreValuesEqual(preVal, postVal))
                            continue;

                        deltas.Add(new SagaMergeDeltaField(
                            spec.ColumnName,
                            SagaAdapterHelpers.ApplyMask(preVal, spec.MaskMode),
                            SagaAdapterHelpers.ApplyMask(postVal, spec.MaskMode),
                            spec.MaskMode));
                    }

                    if (!isInsert && deltas.Count == 0)
                    {
                        noOpCount++;
                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, e.EntityKey, EMergeClassification.NoOp,
                            outcome.PreVer, outcome.PreVer, [], null, false));
                        continue;
                    }

                    var classification = isInsert ? EMergeClassification.Inserted : EMergeClassification.Updated;
                    if (isInsert) insertedCount++;
                    else updatedCount++;

                    if (emitAutoOutbox)
                    {
                        autoOutboxItems.Add(new SagaOutboxExplicitItem(
                            e.SagaId,
                            request.TableName,
                            e.EntityKey,
                            e.KeyHash,
                            isInsert ? 0L : outcome.PreVer,
                            outcome.PostVer,
                            outcome.PostVer,
                            $"{eventPrefix}:{classification}",
                            JsonMode.ToJson(new { entity_key = e.EntityKey, is_insert = isInsert })));
                    }

                    audits.Add(new SagaMergeAuditRecord(
                        request.TableName,
                        e.EntityKey,
                        classification,
                        isInsert ? 0L : outcome.PreVer,
                        outcome.PostVer,
                        deltas,
                        SagaAdapterHelpers.SerializeDeltasJson(deltas),
                        emitAutoOutbox));
                }

                if (request.EmitOutbox)
                {
                    var outboxToWrite = request.ExplicitOutboxItems.Count > 0
                        ? request.ExplicitOutboxItems
                        : autoOutboxItems;

                    foreach (var item in outboxToWrite)
                    {
                        await InsertMssqlOutboxRowAsync(sqlConn, sqlTx, item, ct).ConfigureAwait(false);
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
        if (outboxItems.Count == 0)
            return 0;

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MssqlDriver mssqlDriver)
                throw new InvalidOperationException("Connection is not a valid MSSQL connection.");

            int inserted = await mssqlDriver.ExecuteInTransactionAsync(async (sqlConn, sqlTx, ct) =>
            {
                if (lockKeys != null)
                {
                    foreach (string key in lockKeys
                                 .Where(k => !string.IsNullOrWhiteSpace(k))
                                 .OrderBy(k => SagaAdapterHelpers.Hash64(k.AsSpan()))
                                 .ThenBy(k => k, StringComparer.Ordinal))
                    {
                        await using var lockCmd = sqlConn.CreateCommand();
                        lockCmd.Transaction = sqlTx;
                        lockCmd.CommandText = "DECLARE @__rc INT; EXEC @__rc = sp_getapplock @Resource = @__res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @__rc < 0 THROW 51000, 'MSSQL sp_getapplock failed.', 1;";
                        lockCmd.Parameters.Add(new SqlParameter("@__res", key));
                        await lockCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }
                }

                foreach (var item in outboxItems)
                {
                    await InsertMssqlOutboxRowAsync(sqlConn, sqlTx, item, ct).ConfigureAwait(false);
                }
                return outboxItems.Count;
            }, cancellationToken).ConfigureAwait(false);

            return new ResultBox<int>(inserted);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private static async Task InsertMssqlOutboxRowAsync(
        SqlConnection sqlConn,
        SqlTransaction sqlTx,
        SagaOutboxExplicitItem item,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO [dbo].[saga_outbox] (
                [saga_id], [entity_type], [key_hash], [entity_key],
                [pre_version], [post_version], [sequence_number],
                [event_type], [payload_json], [status]
            )
            VALUES (
                @__outbox_saga_id, @__outbox_entity_type, @__outbox_key_hash, @__outbox_entity_key,
                @__outbox_pre_version, @__outbox_post_version, @__outbox_sequence_number,
                @__outbox_event_type, @__outbox_payload_json, @__outbox_status
            );
            """;

        await using var cmd = sqlConn.CreateCommand();
        cmd.Transaction = sqlTx;
        cmd.CommandText = sql;
        cmd.Parameters.Add(new SqlParameter("@__outbox_saga_id", SqlDbType.UniqueIdentifier) { Value = item.SagaId == Guid.Empty ? Guid.CreateVersion7() : item.SagaId });
        cmd.Parameters.Add(new SqlParameter("@__outbox_entity_type", SqlDbType.NVarChar, 128) { Value = string.IsNullOrWhiteSpace(item.EntityType) ? "unknown" : item.EntityType });
        cmd.Parameters.Add(new SqlParameter("@__outbox_key_hash", SqlDbType.BigInt) { Value = item.KeyHash });
        cmd.Parameters.Add(new SqlParameter("@__outbox_entity_key", SqlDbType.NVarChar, 128) { Value = item.EntityKey ?? string.Empty });
        cmd.Parameters.Add(new SqlParameter("@__outbox_pre_version", SqlDbType.BigInt) { Value = item.PreVersion });
        cmd.Parameters.Add(new SqlParameter("@__outbox_post_version", SqlDbType.BigInt) { Value = item.PostVersion });
        cmd.Parameters.Add(new SqlParameter("@__outbox_sequence_number", SqlDbType.BigInt) { Value = item.SequenceNumber });
        cmd.Parameters.Add(new SqlParameter("@__outbox_event_type", SqlDbType.NVarChar, 128) { Value = item.EventType });
        cmd.Parameters.Add(new SqlParameter("@__outbox_payload_json", SqlDbType.NVarChar, -1) { Value = string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson });
        cmd.Parameters.Add(new SqlParameter("@__outbox_status", SqlDbType.NVarChar, 32) { Value = "NEW" });
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string FormatMssqlQualifiedTable(string qualifiedTable)
    {
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(qualifiedTable, nameof(qualifiedTable));
        int dot = qualifiedTable.IndexOf('.');
        if (dot > 0)
        {
            string schema = qualifiedTable[..dot];
            if (string.Equals(schema, "public", StringComparison.OrdinalIgnoreCase))
                schema = "dbo";
            string table = qualifiedTable[(dot + 1)..];
            return $"[{schema}].[{table}]";
        }
        return $"[{qualifiedTable}]";
    }
}
