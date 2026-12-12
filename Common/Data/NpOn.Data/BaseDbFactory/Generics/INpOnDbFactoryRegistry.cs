using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// DI-backed registry that resolves database driver factories and factory wrappers by <see cref="EDb"/>
/// without hard-coded compile-time dependencies on individual provider packages.
/// </summary>
public interface INpOnDbFactoryRegistry
{
    /// <summary>
    /// Returns <c>true</c> if a provider registration supporting <paramref name="dbType"/> is registered.
    /// </summary>
    bool IsRegistered(EDb dbType);

    /// <summary>
    /// Gets the distinct set of database engines registered in this registry.
    /// </summary>
    IReadOnlyCollection<EDb> RegisteredProviders { get; }

    /// <summary>
    /// Creates an <see cref="IDbDriverFactory"/> for <paramref name="dbType"/> using <paramref name="option"/>.
    /// </summary>
    IDbDriverFactory CreateDriverFactory(EDb dbType, INpOnConnectOption option, int connectionNumber = 1);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for <paramref name="dbType"/> using <paramref name="option"/>.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(EDb dbType, INpOnConnectOption option, int connectionNumber = 1, bool isUseCaching = true);

    /// <summary>
    /// Creates an <see cref="IDbFactoryWrapper"/> for <paramref name="dbType"/> using <paramref name="connectionString"/>.
    /// </summary>
    IDbFactoryWrapper CreateFactoryWrapper(EDb dbType, string connectionString, int connectionNumber = 1, bool isUseCaching = true);
}
