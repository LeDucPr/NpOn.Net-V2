using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.Neo4JExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;

/// <summary>
/// Registers Neo4j driver and factory wrapper creation with <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public sealed class Neo4jProviderRegistration : INpOnDbProviderRegistration
{
    private const int MinimumConnectionNumber = 1;

    /// <inheritdoc />
    public EDb DbType => EDb.Neo4J;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new Neo4JDriverFactory(option, normalizedConnections);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        INpOnConnectOption option,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new Neo4JFactoryWrapper(option, normalizedConnections, isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        string connectionString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        INpOnConnectOption option = new Neo4JConnectOption().SetConnectionString(connectionString);
        return new Neo4JFactoryWrapper(option, normalizedConnections, isUseCaching);
    }
}
