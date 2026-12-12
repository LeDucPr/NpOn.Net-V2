using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory.FactoryResults;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Npgsql;
using NpgsqlTypes;

namespace Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;

public class YugaByteFactoryWrapper : BaseDbFactoryWrapper, IYugaByteFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities { get; } = new()
    {
        Engine = EDb.YugaBytePg,
        SupportsAcidOcc = true,
        SupportsReturningDelta = true,
        SupportsMultiDocAcidTransactions = true,
        SupportsAdvisoryLocks = true,
        SupportsTransactionalOutbox = true,
        MergeSemantics = ESagaMergeSemantics.AtomicUpsertReturning,
        DiagnosticReason = "YugaByteDB YSQL inherits PostgreSQL wire ACID/RETURNING semantics and translates Raft SQLSTATE 40001/40P01 serialization conflicts for OCC retry."
    };
    public YugaByteFactoryWrapper(
        string openConnectString, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.YugaBytePg;
        Factory = new YugaByteDriverFactory(
            option: new YugaByteConnectOption()
                .SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public YugaByteFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.YugaBytePg;
        if (connectOption is not YugaByteConnectOption)
            throw new ArgumentException("connectOption must be a YugaByteConnectOption");
        Factory = new YugaByteDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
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

        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(list, ERepositoryAction.Add, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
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

        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(list, ERepositoryAction.Merge, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
        return await ExecuteAsync(dbCommand);
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) = GetParams(domains, ERepositoryAction.Delete);

        INpOnDbCommand dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
        return await ExecuteAsync(dbCommand);
    }

    private (string commandText, List<INpOnDbCommandParam> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        // Reuse Postgres utility methods for SQL generation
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

        List<INpOnDbCommandParam> parameters = npgsqlParameters
            .Select(p => new NpOnDbCommandParam<NpgsqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.NpgsqlDbType
            })
            .Cast<INpOnDbCommandParam>()
            .ToList();
        return (commandText, parameters);
    }

    public override Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnRepositoryCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnRepositoryCommand);
        if (npOnRepositoryCommand.ExecType == EExecType.ExecFunc)
        {
            var typedParameters = npOnRepositoryCommand.Parameters?.ToList();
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
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, actionType, isUseDefaultWhenNull);
        return new NpOnDbCommand(DbType, commandText, parameters);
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

        var parameters = npgsqlParameters
            .Select(p => new NpOnDbCommandParam<NpgsqlDbType>
            {
                ParamName = p.ParameterName,
                ParamValue = p.Value ?? DBNull.Value,
                ParamType = p.NpgsqlDbType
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
            if (connection.Driver is YugaByteDriver ybDriver)
            {
                return await ybDriver.BinaryCopyAsync(tableName, columns, rawData).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid YugaByteDB connection.");
        }, isReadOnlyOrIdempotent: false);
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
            if (connection.Driver is YugaByteDriver ybDriver)
            {
                return await ybDriver.BinaryCopyAsync(batch.TableName, batch.ColumnNames, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid YugaByteDB connection.");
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
            if (connection.Driver is YugaByteDriver ybDriver)
            {
                return await ybDriver.BinaryMergeAsync(batch.TableName, batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid YugaByteDB connection.");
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
            if (connection.Driver is YugaByteDriver ybDriver)
            {
                return await ybDriver.BinaryCopyAsync(tableName, columns, rows, columnTypes, cancellationToken).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid YugaByteDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is YugaByteDriver ybDriver)
            {
                var res = await ybDriver.ExecuteInTransactionAsync(action, cancellationToken).ConfigureAwait(false);
                return new ResultBox<TResult>(res);
            }
            throw new InvalidOperationException("Connection is not a valid YugaByteDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private sealed class ResultBox<T>(T value)
    {
        public T Value { get; } = value;
    }

    public static bool IsRaftSerializationConflict(Exception? ex) =>
        PostgresSagaAdapterSupport.IsSerializationConflict(ex);

    public static Exception TranslateConflictIfSerializationFailure(
        Exception ex,
        string entityTypeName,
        string entityKey,
        long expectedVersion)
    {
        if (IsRaftSerializationConflict(ex))
        {
            return new SagaAdapterConflictException(
                entityTypeName,
                entityKey,
                expectedVersion,
                innerException: ex);
        }

        return ex;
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
        PostgresSagaAdapterSupport.BuildLockCommand(EDb.YugaBytePg, lockKey);

    public Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ExecuteSagaMergeAsync(this, EDb.YugaBytePg, request, cancellationToken);

    public Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default) =>
        PostgresSagaAdapterSupport.ExecuteOutboxOnlyAsync(this, EDb.YugaBytePg, outboxItems, lockKeys, cancellationToken);
}
