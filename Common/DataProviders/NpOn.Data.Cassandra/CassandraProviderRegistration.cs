using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory.FactoryResults;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.CassandraFactory;

/// <summary>
/// Registers Cassandra and ScyllaDB driver and factory wrapper creation with <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public sealed class CassandraProviderRegistration : INpOnDbProviderRegistration
{
    private const int MinimumConnectionNumber = 1;

    /// <inheritdoc />
    public EDb DbType => EDb.Cassandra;

    /// <inheritdoc />
    public bool Supports(EDb dbType) => dbType is EDb.Cassandra or EDb.ScyllaDb;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new CassandraDriverFactory(
            option,
            (option as CassandraConnectOption)?.PoolStore,
            normalizedConnections);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        INpOnConnectOption option,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new CassandraFactoryWrapper(
            option,
            (option as CassandraConnectOption)?.PoolStore,
            normalizedConnections,
            isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        string connectionString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        INpOnConnectOption option = new CassandraConnectOption().SetConnectionString(connectionString);
        return new CassandraFactoryWrapper(
            option,
            poolStore: null,
            connectionNumber: normalizedConnections,
            isUseCaching: isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        EDb dbType,
        INpOnConnectOption option,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        if (!Supports(dbType))
            throw new NotSupportedException(
                $"Database provider '{dbType}' is not supported by {nameof(CassandraProviderRegistration)}.");

        ArgumentNullException.ThrowIfNull(option);
        if (option is CassandraConnectOption cassandraOption)
        {
            cassandraOption.SetDbType(dbType);
        }

        return CreateFactoryWrapper(option, connectionNumber, isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        EDb dbType,
        string connectionString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        if (!Supports(dbType))
            throw new NotSupportedException(
                $"Database provider '{dbType}' is not supported by {nameof(CassandraProviderRegistration)}.");

        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        CassandraConnectOption option = new CassandraConnectOption().SetDbType(dbType);
        option.SetConnectionString(connectionString);
        return new CassandraFactoryWrapper(
            option,
            poolStore: null,
            connectionNumber: normalizedConnections,
            isUseCaching: isUseCaching);
    }
}
