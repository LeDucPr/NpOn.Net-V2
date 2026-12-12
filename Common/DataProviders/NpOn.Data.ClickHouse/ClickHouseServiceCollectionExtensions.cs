using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory.FactoryResults;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.ClickHouseAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering ClickHouse UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class ClickHouseServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;
    private const string ReadReplicaConfigKey = "ClickhouseReadReplicaConnectionStrings";
    private const string LegacyReadReplicaConfigKey = "ClickHouseReadReplicaConnectionStrings";

    /// <summary>
    /// Registers ClickHouse UDAL services and <see cref="ClickHouseProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddClickHouse(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddClickHouse(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers ClickHouse UDAL services using <see cref="ClickHouseProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddClickHouse(
        this IServiceCollection services,
        Action<ClickHouseProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddClickHouse(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        ClickHouseProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, ClickHouseProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseClickhouse.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IClickHouseFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.ClickhouseConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.ClickhouseConnectionString.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.ClickhouseConnectionNumber)
                    ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.ClickhouseConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new ClickHouseFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }

    /// <summary>
    /// Opt-in extension that attaches one or more ClickHouse Read Replica HTTP endpoints to an already-registered
    /// <see cref="IClickHouseFactoryWrapper"/> and exposes <see cref="IClickHouseReadFactoryWrapper"/>.
    /// </summary>
    public static IServiceCollection AddClickHouseReadReplicas(
        this IServiceCollection services,
        Action<DbReadReplicaOptions>? configure = null,
        IObjectPoolStore? poolStore = null,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new DbReadReplicaOptions();
        configure?.Invoke(options);

        if (options.Replicas.Count == 0)
        {
            string? configured = configuration?.ResolveConfigValue(EApplicationConfiguration.ClickhouseReadReplicaConnectionStrings)
                                 ?? EApplicationConfiguration.ClickhouseReadReplicaConnectionStrings.GetAppSettingConfig()
                                 ?? Environment.GetEnvironmentVariable(ReadReplicaConfigKey)
                                 ?? Environment.GetEnvironmentVariable(LegacyReadReplicaConfigKey);

            ReadReplicaDiRegistrationHelper.TryPopulateFromDelimitedConfig(options, configured);
        }

        return ReadReplicaDiRegistrationHelper.DecorateWithReadReplicas<
            IClickHouseFactoryWrapper,
            IClickHouseReadFactoryWrapper,
            ReadReplicaClickHouseFactoryWrapper>(
            services,
            EDb.ClickHouse,
            options,
            (sp, endpoint, connNum) =>
            {
                var opt = new ClickHouseConnectOption();
                opt.SetConnectionString(endpoint.ConnectionString);
                return new ClickHouseDriverFactory(
                    option: opt,
                    poolStore: poolStore ?? sp.GetService<IObjectPoolStore>(),
                    connectionNumber: connNum > 0 ? connNum : DefaultConnectionNumber);
            },
            (primary, executor) => new ReadReplicaClickHouseFactoryWrapper(primary, executor));
    }
}
