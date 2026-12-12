using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Provider registration contract implemented independently by each UDAL database provider package
/// and discovered by <see cref="INpOnDbFactoryRegistry"/>.
/// </summary>
public interface INpOnDbProviderRegistration
{
    /// <summary>
    /// Gets the primary database engine type handled by this provider registration.
    /// </summary>
    EDb DbType { get; }

    /// <summary>
    /// Determines whether this provider registration supports the specified <paramref name="dbType"/>.
    /// </summary>
    bool Supports(EDb dbType) => DbType == dbType;

    /// <summary>
    /// Creates an <see cref="IDbDriverFactory"/> for the given connection option and pool size.
    /// </summary>
    IDbDriverFactory CreateDriverFactory(INpOnConnectOption option, int connectionNumber = 1);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for the given connection option.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(INpOnConnectOption option, int connectionNumber = 1, bool isUseCaching = true);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for the given connection string.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(string connectionString, int connectionNumber = 1, bool isUseCaching = true);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for the specified <paramref name="dbType"/> and connection option.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(EDb dbType, INpOnConnectOption option, int connectionNumber = 1, bool isUseCaching = true)
        => CreateFactoryWrapper(option, connectionNumber, isUseCaching);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for the specified <paramref name="dbType"/> and connection string.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(EDb dbType, string connectionString, int connectionNumber = 1, bool isUseCaching = true)
        => CreateFactoryWrapper(connectionString, connectionNumber, isUseCaching);
}
