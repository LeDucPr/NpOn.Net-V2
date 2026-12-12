using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.ElasticSearchFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.ElasticSearchAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering ElasticSearch UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class ElasticSearchServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers ElasticSearch UDAL services and <see cref="ElasticSearchProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddElasticSearch(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddElasticSearch(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers ElasticSearch UDAL services using <see cref="ElasticSearchProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddElasticSearch(
        this IServiceCollection services,
        Action<ElasticSearchProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddElasticSearch(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        ElasticSearchProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, ElasticSearchProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseElasticSearch.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IElasticSearchFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.ElasticSearchConnectStrings)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.ElasticSearchConnectStrings.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.ElasticSearchConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.ElasticSearchConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            _ = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new ElasticSearchFactoryWrapper(
                resolvedConnection ?? string.Empty,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
