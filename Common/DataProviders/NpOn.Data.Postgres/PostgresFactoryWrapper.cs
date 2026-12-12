using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Npgsql;
using NpgsqlTypes;

namespace Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

public class PostgresFactoryWrapper : BaseDbFactoryWrapper, IPostgresFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.Postgres,
        SupportsAcidOcc = true,
        SupportsReturningDelta = true,
        SupportsMultiDocAcidTransactions = true,
        SupportsAdvisoryLocks = true,
        SupportsTransactionalOutbox = true,
        MergeSemantics = ESagaMergeSemantics.AtomicUpsertReturning,
        DiagnosticReason = "PostgreSQL supports full ACID transactions, 64-bit pg_advisory_xact_lock, and ON CONFLICT ... RETURNING (xmax = 0)."
    };
    public PostgresFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Postgres;
        Factory = new PostgresDriverFactory(
            option: new PostgresConnectOption()
                .SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public PostgresFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Postgres;
        if (connectOption is not PostgresConnectOption)
            throw new ArgumentException("connectOption must be a PostgresConnectOption");
        Factory = new PostgresDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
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
            return await BulkCopy(list, isUseDefaultWhenNull).ConfigureAwait(false);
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
            var schema = BulkDomainRowExtractor.GetOrCompileSchema(list[0].GetType());
            if (schema.PrimaryKeyColumns.Length > 0)
            {
                return await BulkMerge(list, isUseDefaultWhenNull).ConfigureAwait(false);
            }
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
        (string commandText, IEnumerable<NpgsqlParameter> npgsqlParameters) = actionType switch
        {
            ERepositoryAction.Add => domains.Cast<BaseDomain>().ToList()
                .ToPostgresParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => domains.Cast<BaseDomain>().ToList()
                .ToPostgresParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => domains.Cast<BaseDomain>().ToList()
                .ToPostgresParamsDelete(isUseDefaultWhenNull),
            ERepositoryAction.Merge => domains.Cast<BaseDomain>().ToList()
                .ToPostgresParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };

        var parameters = new List<INpOnDbCommandParam>();
        foreach (var p in npgsqlParameters)
        {
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.NpgsqlDbType
            });
        }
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
                npOnRepositoryCommand.Parameters?.OfType<INpOnDbCommandParam /*<NpgsqlDbType>*/>().ToList();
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
        
        (string commandText, List<NpgsqlParameter> npgsqlParameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToPostgresParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToPostgresParamsUpdate(tableName),
            ERepositoryAction.Merge => tableWrapper.ToPostgresParamsMerge(tableName),
            ERepositoryAction.Delete => tableWrapper.ToPostgresParamsDelete(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        var parameters = new List<INpOnDbCommandParam>(npgsqlParameters.Count);
        for (int i = 0; i < npgsqlParameters.Count; i++)
        {
            var p = npgsqlParameters[i];
            parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.NpgsqlDbType
            });
        }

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
            if (connection.Driver is PostgresDriver pgDriver)
            {
                return await pgDriver.BinaryCopyAsync(tableName, columns, rawData);
            }
            throw new InvalidOperationException("Connection is not a valid Postgres connection.");
        }, isReadOnlyOrIdempotent: false);
    }

    public async Task<INpOnWrapperResult?> BinaryCopy(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        IReadOnlyList<NpgsqlDbType>? columnTypes = null,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is PostgresDriver pgDriver)
            {
                return await pgDriver.BinaryCopyAsync(tableName, columns, rows, columnTypes, cancellationToken).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Postgres connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is PostgresDriver pgDriver)
            {
                var res = await pgDriver.ExecuteInTransactionAsync(action, cancellationToken).ConfigureAwait(false);
                return new ResultBox<TResult>(res);
            }
            throw new InvalidOperationException("Connection is not a valid Postgres connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private sealed class ResultBox<T>(T value)
    {
        public T Value { get; } = value;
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
            if (connection.Driver is PostgresDriver pgDriver)
            {
                return await pgDriver.BinaryCopyAsync(batch.TableName, batch.ColumnNames, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Postgres connection.");
        }, isReadOnlyOrIdempotent: false);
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
            if (connection.Driver is PostgresDriver pgDriver)
            {
                return await pgDriver.BinaryMergeAsync(batch.TableName, batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Postgres connection.");
        }, isReadOnlyOrIdempotent: false);
    }

    public Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ReadVersionsAsync(this, qualifiedTable, pkColumn, pkValues, versionColumn, cancellationToken);

    public Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ReadVersionAsync(this, qualifiedTable, pkColumn, pkValue, versionColumn, cancellationToken);

    public IBaseNpOnDbCommand? BuildLockCommand(string lockKey) =>
        PostgresSagaAdapterSupport.BuildLockCommand(EDb.Postgres, lockKey);

    public Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ExecuteSagaMergeAsync(this, EDb.Postgres, request, cancellationToken);

    public Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ExecuteOutboxOnlyAsync(this, EDb.Postgres, outboxItems, lockKeys, cancellationToken);
}