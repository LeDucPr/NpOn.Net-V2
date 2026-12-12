using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory.FactoryResults;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.MySqlAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering MySQL UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class MySqlServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;
    private const string ReadReplicaConfigKey = "MySqlReadReplicaConnectionStrings";

    /// <summary>
    /// Registers MySQL UDAL services and <see cref="MySqlProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddMySql(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddMySql(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers MySQL UDAL services using <see cref="MySqlProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddMySql(
        this IServiceCollection services,
        Action<MySqlProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddMySql(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        MySqlProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, MySqlProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseMySql.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IMySqlFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.MySqlConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.MySqlConnectionString.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.MySqlConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.MySqlConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new MySqlFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }

    /// <summary>
    /// Opt-in extension that attaches one or more MySQL Read Replicas to an already-registered
    /// <see cref="IMySqlFactoryWrapper"/> and exposes <see cref="IMySqlReadFactoryWrapper"/>.
    /// </summary>
    public static IServiceCollection AddMySqlReadReplicas(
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
            string? configured = configuration?.ResolveConfigValue(EApplicationConfiguration.MySqlReadReplicaConnectionStrings)
                                 ?? EApplicationConfiguration.MySqlReadReplicaConnectionStrings.GetAppSettingConfig()
                                 ?? Environment.GetEnvironmentVariable(ReadReplicaConfigKey);
            ReadReplicaDiRegistrationHelper.TryPopulateFromDelimitedConfig(options, configured);
        }

        return ReadReplicaDiRegistrationHelper.DecorateWithReadReplicas<
            IMySqlFactoryWrapper,
            IMySqlReadFactoryWrapper,
            ReadReplicaMySqlFactoryWrapper>(
            services,
            EDb.MySql,
            options,
            (sp, endpoint, connNum) => new MySqlDriverFactory(
                option: new MySqlConnectOption().SetConnectionString(endpoint.ConnectionString),
                poolStore: poolStore ?? sp.GetService<IObjectPoolStore>(),
                connectionNumber: connNum > 0 ? connNum : DefaultConnectionNumber),
            (primary, executor) => new ReadReplicaMySqlFactoryWrapper(primary, executor));
    }
}
