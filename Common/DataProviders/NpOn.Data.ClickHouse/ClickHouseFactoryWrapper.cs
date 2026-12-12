using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory.FactoryResults;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

public class ClickHouseFactoryWrapper : BaseDbFactoryWrapper, IClickHouseFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.ClickHouse,
        SupportsAcidOcc = false,
        SupportsReturningDelta = false,
        SupportsMultiDocAcidTransactions = false,
        SupportsAdvisoryLocks = false,
        SupportsTransactionalOutbox = false,
        MergeSemantics = ESagaMergeSemantics.AppendOnlyVersioned,
        DiagnosticReason = "ClickHouse ReplacingMergeTree is append-only without ACID transactions or row-level OCC CAS. Use FINAL + is_deleted = 0 for read reconciliation."
    };
    public ClickHouseFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.ClickHouse;
        var op = new ClickHouseConnectOption();
        op.SetConnectionString(openConnectString);
        Factory = new ClickHouseDriverFactory(
            option: op,
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public ClickHouseFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.ClickHouse;
        if (connectOption is not ClickHouseConnectOption)
            throw new ArgumentException("connectOption must be a ClickHouseConnectOption");
        Factory = new ClickHouseDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    #region Implement

    private const int MaxInsertBatchSize = 100;

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        return await ExecuteBatchedInsertAsync(domains, ERepositoryAction.Add, isUseDefaultWhenNull);
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);
        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        return await ExecuteBatchedInsertAsync(domains, ERepositoryAction.Merge, isUseDefaultWhenNull);
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        return await ExecuteBatchedInsertAsync(domains, ERepositoryAction.Add, isUseDefaultWhenNull);
    }

    public async Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        return await ExecuteBatchedInsertAsync(domains, ERepositoryAction.Merge, isUseDefaultWhenNull);
    }

    public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
        => BulkCopy(table, tableName, CancellationToken.None);

    public async Task<INpOnWrapperResult?> BulkCopy(
        INpOnTableWrapper table,
        string tableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        cancellationToken.ThrowIfCancellationRequested();

        if (table.NameToIndexMap == null || table.RawData == null)
            throw new ArgumentException("Table must provide fast-path NameToIndexMap and RawData for BulkCopy.");

        var columns = table.NameToIndexMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var rawData = table.RawData;

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is ClickHouseDriver chDriver)
            {
                return await chDriver.BulkInsertAsync(tableName, columns, rawData, cancellationToken).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid ClickHouse connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    private async Task<INpOnWrapperResult?> ExecuteBatchedInsertAsync<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existingList ? existingList : domains.ToList();
        if (list.Count == 0)
            return null;

        // Use Native RowBinary ClickHouseBulkCopy via shared Dynamic IL Emit extractor (100x-500x faster than parameterized SQL).
        var (tableName, columnNames, rows) = BulkDomainRowExtractor.Extract(
            list,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: true,
            pruneAllDefaultColumns: false);

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is ClickHouseDriver chDriver)
            {
                return await chDriver.BulkInsertAsync(tableName, columnNames, rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid ClickHouse connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        var (commandText, parameters) = GetParams<T>(domains, ERepositoryAction.Delete);
        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
        return await ExecuteAsync(dbCommand);
    }

    private (string commandText, List<INpOnDbCommandParam> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        List<BaseDomain> list = domains.Cast<BaseDomain>().ToList();
        return actionType switch
        {
            ERepositoryAction.Add => list.ToClickHouseParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => list.ToClickHouseParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => list.ToClickHouseParamsDelete(),
            ERepositoryAction.Merge => list.ToClickHouseParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };
    }

    #endregion Implement

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        var (commandText, parameters) = GetParams(domains, actionType, isUseDefaultWhenNull);
        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        if (table is not INpOnTableWrapper tableWrapper)
            throw new ArgumentException("table must be an INpOnTableWrapper");

        var (commandText, parameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToClickHouseParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToClickHouseParamsUpdate(tableName),
            ERepositoryAction.Delete => tableWrapper.ToClickHouseParamsDelete(tableName),
            ERepositoryAction.Merge => tableWrapper.ToClickHouseParamsMerge(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    public override async Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnExecuteCommand);
        List<INpOnDbCommandParam>? parameters = npOnExecuteCommand.Parameters?.ToList();
        if (npOnExecuteCommand.ExecType == EExecType.ExecFunc)
        {
            INpOnDbExecFuncCommand funcCommand =
                new NpOnDbExecFuncCommand(DbType, npOnExecuteCommand.CommandText, parameters)
                    .WithQueryAccessMode(npOnExecuteCommand.AccessMode);
            return await ExecuteAsync(funcCommand).ConfigureAwait(false);
        }

        INpOnDbCommand dbCommand = new NpOnDbCommand(
                DbType,
                npOnExecuteCommand.CommandText,
                parameters ?? new List<INpOnDbCommandParam>())
            .WithQueryAccessMode(npOnExecuteCommand.AccessMode);
        return await ExecuteAsync(dbCommand).ConfigureAwait(false);
    }

    public static string BuildReplacingMergeTreeFinalQuery(
        string tableName,
        IReadOnlyList<string> columns,
        string? whereClause = null,
        string versionColumn = "version",
        string? isDeletedColumn = "is_deleted",
        bool useArgMax = false,
        string? primaryKeyColumn = null)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));
        if (columns == null || columns.Count == 0)
            throw new ArgumentException("At least one column must be selected.", nameof(columns));

        foreach (string col in columns)
            SqlIdentifierValidator.EnsureValidIdentifier(col, nameof(columns));

        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        if (!string.IsNullOrWhiteSpace(isDeletedColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(isDeletedColumn, nameof(isDeletedColumn));

        if (!useArgMax)
        {
            var sb = new StringBuilder(256);
            sb.Append("SELECT ").Append(string.Join(", ", columns)).Append(" FROM ").Append(cleanTable).Append(" FINAL");

            var predicates = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(isDeletedColumn))
                predicates.Add($"{isDeletedColumn} = 0");
            if (!string.IsNullOrWhiteSpace(whereClause))
                predicates.Add($"({whereClause})");

            if (predicates.Count > 0)
                sb.Append(" WHERE ").Append(string.Join(" AND ", predicates));

            return sb.ToString();
        }

        if (string.IsNullOrWhiteSpace(primaryKeyColumn))
            throw new ArgumentException("primaryKeyColumn is required when useArgMax is true.", nameof(primaryKeyColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(primaryKeyColumn, nameof(primaryKeyColumn));

        var selectParts = new List<string>(columns.Count);
        foreach (string col in columns)
        {
            if (string.Equals(col, primaryKeyColumn, StringComparison.OrdinalIgnoreCase))
                selectParts.Add(col);
            else if (string.Equals(col, versionColumn, StringComparison.OrdinalIgnoreCase))
                selectParts.Add($"max({versionColumn}) AS {versionColumn}");
            else
                selectParts.Add($"argMax({col}, {versionColumn}) AS {col}");
        }

        var argSb = new StringBuilder(256);
        argSb.Append("SELECT ").Append(string.Join(", ", selectParts)).Append(" FROM ").Append(cleanTable);
        if (!string.IsNullOrWhiteSpace(whereClause))
            argSb.Append(" WHERE ").Append(whereClause);
        argSb.Append(" GROUP BY ").Append(primaryKeyColumn);
        if (!string.IsNullOrWhiteSpace(isDeletedColumn))
            argSb.Append(" HAVING argMax(").Append(isDeletedColumn).Append(", ").Append(versionColumn).Append(") = 0");

        return argSb.ToString();
    }

    public Task<INpOnWrapperResult?> QueryReplacingMergeTreeFinalAsync(
        string tableName,
        IReadOnlyList<string> columns,
        string? whereClause = null,
        string versionColumn = "version",
        string? isDeletedColumn = "is_deleted",
        bool useArgMax = false,
        string? primaryKeyColumn = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string sql = BuildReplacingMergeTreeFinalQuery(
            tableName, columns, whereClause, versionColumn, isDeletedColumn, useArgMax, primaryKeyColumn);
        return ExecuteAsync(sql, []);
    }

    public Task<INpOnWrapperResult?> BulkAppendVersionsAsync<T>(
        IEnumerable<T> domains,
        bool isUseDefaultWhenNull = false,
        CancellationToken cancellationToken = default) where T : BaseDomain
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ExecuteBatchedInsertAsync(domains, ERepositoryAction.Add, isUseDefaultWhenNull);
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

        string sql = $"SELECT {versionColumn} FROM {cleanTable} FINAL WHERE {pkColumn} = @__ver_pk ORDER BY {versionColumn} DESC LIMIT 1";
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
            inParams.Add($"@{pName}");
            parameters.Add(new NpOnDbCommandParam(pName, distinctIds[i]));
        }

        string sql = $"SELECT {pkColumn}, {versionColumn} FROM {cleanTable} FINAL WHERE {pkColumn} IN ({string.Join(", ", inParams)})";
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

        // Fail-Fast enforcement: ClickHouse does not support ACID OCC, advisory locks, or atomic Outbox transactions
        if (request.UseOcc)
            SagaCapabilities.EnsureAcidOccSupported(request.TableName);

        if (request.EmitOutbox || request.ExplicitOutboxItems.Count > 0)
            SagaCapabilities.EnsureMultiDocAcidSupported($"{request.TableName} + Transactional Outbox");

        if (request.LockKeys.Count > 0)
            SagaCapabilities.EnsureAdvisoryLockSupported(request.TableName);

        if (request.Entities.Count == 0)
            return new SagaMergeBatchResult();

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(request.QualifiedTableName));

        string[] colNames = request.Columns.Select(c => c.ColumnName).ToArray();
        var rows = new object?[request.Entities.Count][];
        for (int r = 0; r < request.Entities.Count; r++)
        {
            var src = request.Entities[r].ColumnValues;
            var row = new object?[colNames.Length];
            for (int c = 0; c < colNames.Length; c++)
            {
                object? val = src[c];
                if (val == null && request.Columns[c].MemberType == typeof(string))
                    val = string.Empty;
                row[c] = val;
            }
            rows[r] = row;
        }

        using var res = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is ClickHouseDriver chDriver)
                return await chDriver.BulkInsertAsync(cleanTable, colNames, rows, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("Connection is not a valid ClickHouse connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        if (res == null || !res.Status)
            throw res?.LastException ?? new InvalidOperationException(res?.ErrorMessage ?? "ClickHouse append-only BulkInsert failed.");

        var audits = new List<SagaMergeAuditRecord>(request.Entities.Count);
        for (int r = 0; r < request.Entities.Count; r++)
        {
            var e = request.Entities[r];
            audits.Add(new SagaMergeAuditRecord(
                request.TableName, e.EntityKey, EMergeClassification.Inserted,
                0L, e.ExpectedVersion ?? 1L, [], null, false));
        }

        return new SagaMergeBatchResult
        {
            InsertedCount = request.Entities.Count,
            AuditRecords = audits
        };
    }
}
