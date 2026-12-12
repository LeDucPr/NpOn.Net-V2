using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory.FactoryResults;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

/// <summary>
/// Registers ClickHouse driver and factory wrapper creation with <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public sealed class ClickHouseProviderRegistration : INpOnDbProviderRegistration
{
    private const int MinimumConnectionNumber = 1;

    /// <inheritdoc />
    public EDb DbType => EDb.ClickHouse;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new ClickHouseDriverFactory(option, poolStore: null, normalizedConnections);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        INpOnConnectOption option,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new ClickHouseFactoryWrapper(option, poolStore: null, normalizedConnections, isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        string connectionString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new ClickHouseFactoryWrapper(connectionString, poolStore: null, normalizedConnections, isUseCaching);
    }
}
