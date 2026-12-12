using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory.FactoryResults;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.MssqlFactory;

/// <summary>
/// Registers SQL Server (MSSQL) driver and factory wrapper creation with <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public sealed class MssqlProviderRegistration : INpOnDbProviderRegistration
{
    private const int MinimumConnectionNumber = 1;

    /// <inheritdoc />
    public EDb DbType => EDb.Mssql;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        int normalizedConnections = connectionNumber > 0 ? connectionNumber : MinimumConnectionNumber;
        return new MssqlDriverFactory(
            option,
            (option as MssqlConnectOption)?.PoolStore,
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
        return new MssqlFactoryWrapper(
            option,
            (option as MssqlConnectOption)?.PoolStore,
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
        return new MssqlFactoryWrapper(connectionString, poolStore: null, normalizedConnections, isUseCaching);
    }
}
