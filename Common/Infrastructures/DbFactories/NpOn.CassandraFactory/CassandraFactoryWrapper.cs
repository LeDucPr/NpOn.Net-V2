using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory.FactoryResults;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.CassandraFactory;

public class CassandraFactoryWrapper : BaseDbFactoryWrapper, ICassandraFactoryWrapper, IActionGenerator
{
    public CassandraFactoryWrapper(string connectString,
        string keyspace, string[] contactAddresses, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Cassandra;
        Factory = new CassandraDriverFactory(
#pragma warning disable CS0618 // Type or member is obsolete
            option: new CassandraConnectOption()
                .SetKeyspace(keyspace)
#pragma warning restore CS0618 // Type or member is obsolete
                .SetConnectionString(connectString)
                .SetContactAddresses(contactAddresses),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public CassandraFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Cassandra;
        if (connectOption is not CassandraConnectOption)
            throw new ArgumentException("connectOption must be a CassandraConnectOption");
        Factory = new CassandraDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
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

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            // In CQL (Cassandra/ScyllaDB), INSERT is natively an UPSERT (MERGE).
            return await BulkMerge(list, isUseDefaultWhenNull).ConfigureAwait(false);
        }

        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(list, ERepositoryAction.Merge, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) = GetParams(domains, ERepositoryAction.Delete);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    private (string commandText, List<INpOnDbCommandParam> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) = actionType switch
        {
            ERepositoryAction.Add => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsDelete(isUseDefaultWhenNull),
            ERepositoryAction.Merge => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };

        return (commandText, parameters);
    }

    public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnRepositoryCommand)
    {
        if (npOnRepositoryCommand.ExecType == EExecType.ExecFunc)
        {
            var typedParameters =
                npOnRepositoryCommand.Parameters?.OfType<INpOnDbCommandParam>().ToList();
            return ExecuteFuncParams(npOnRepositoryCommand.CommandText, typedParameters);
        }

        return ExecuteAsync(npOnRepositoryCommand.CommandText, npOnRepositoryCommand.Parameters?.ToList() ?? []);
    }

    #endregion Implement

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, actionType, isUseDefaultWhenNull);
        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        return dbCommand;
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        table.CheckBuildTableActionCommand(action, tableName);
        
        var tableWrapper = (INpOnTableWrapper)table;
        
        (string commandText, List<INpOnDbCommandParam> parameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToCassandraParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToCassandraParamsUpdate(tableName),
            ERepositoryAction.Merge => tableWrapper.ToCassandraParamsMerge(tableName),
            ERepositoryAction.Delete => tableWrapper.ToCassandraParamsDelete(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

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
            if (connection.Driver is CassandraDriver cassDriver)
            {
                return await cassDriver.BulkInsertAsync(tableName, columns, rawData).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Cassandra/ScyllaDB connection.");
        });
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        var (tableName, columnNames, rows) = BulkDomainRowExtractor.Extract(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is CassandraDriver cassDriver)
            {
                return await cassDriver.BulkInsertAsync(tableName, columnNames, rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Cassandra/ScyllaDB connection.");
        });
    }

    public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        // In CQL (Cassandra/ScyllaDB), INSERT is natively an UPSERT (MERGE).
        return BulkCopy(domains, isUseDefaultWhenNull);
    }
}
