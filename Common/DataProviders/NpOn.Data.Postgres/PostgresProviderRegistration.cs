using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

/// <summary>
/// Registers PostgreSQL driver and factory wrapper creation with <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public sealed class PostgresProviderRegistration : INpOnDbProviderRegistration
{
    private const int MinimumConnectionNumber = 1;

    /// <inheritdoc />
    public EDb DbType => EDb.Postgres;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new PostgresDriverFactory(
            option,
            (option as PostgresConnectOption)?.PoolStore,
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
        return new PostgresFactoryWrapper(
            option,
            (option as PostgresConnectOption)?.PoolStore,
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
        return new PostgresFactoryWrapper(
            connectionString,
            poolStore: null,
            connectionNumber: normalizedConnections,
            isUseCaching: isUseCaching);
    }
}
