using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.DuckDbAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering DuckDB UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class DuckDbServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 8;

    /// <summary>
    /// Registers DuckDB UDAL services and <see cref="DuckDbProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddDuckDb(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddDuckDb(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers DuckDB UDAL services using <see cref="DuckDbProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddDuckDb(
        this IServiceCollection services,
        Action<DuckDbProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddDuckDb(configure);
        return services;
    }

    internal static void RegisterCore(IServiceCollection services, DuckDbProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, DuckDbProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        services.TryAddSingleton<IDuckDbFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.DuckDbConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.DuckDbConnectionString.GetAppSettingConfig()
                  ?? "DataSource=:memory:";

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.DuckDbConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new DuckDbFactoryWrapper(
                resolvedConnection,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
