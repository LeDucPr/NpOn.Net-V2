using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.CassandraAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering Cassandra / ScyllaDB UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class CassandraServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers Cassandra / ScyllaDB UDAL services and <see cref="CassandraProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddCassandra(
        this IServiceCollection services,
        string? keyspace = null,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddCassandra(options =>
        {
            options.Keyspace = keyspace;
            options.ConnectionString = connectionString;
            options.ConnectionNumber = connectionNumber;
            options.PoolStore = poolStore;
        }, enforceAppToggleWhenNoConnectionString: true);
        return services;
    }

    /// <summary>
    /// Registers Cassandra / ScyllaDB UDAL services using <see cref="CassandraProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddCassandra(
        this IServiceCollection services,
        Action<CassandraProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddCassandra(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        CassandraProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, CassandraProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseCassandra.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<ICassandraFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.CassandraConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.CassandraConnectionString.GetAppSettingConfig();

            string? resolvedKeyspace = !string.IsNullOrWhiteSpace(options.Keyspace)
                ? options.Keyspace
                : config?.ResolveConfigValue(EApplicationConfiguration.CassandraKeySpace)
                  ?? EApplicationConfiguration.CassandraKeySpace.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.CassandraConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.CassandraConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            string[] contactAddresses = options.ContactAddresses is { Length: > 0 }
                ? options.ContactAddresses
                : string.IsNullOrWhiteSpace(resolvedConnection)
                    ? Array.Empty<string>()
                    : resolvedConnection.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return new CassandraFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedKeyspace ?? string.Empty,
                contactAddresses,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
