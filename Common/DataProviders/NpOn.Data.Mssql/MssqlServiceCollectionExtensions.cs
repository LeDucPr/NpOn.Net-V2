using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory.FactoryResults;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.MssqlAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering SQL Server (MSSQL) UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class MssqlServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;
    private const string ReadReplicaConfigKey = "MssqlReadReplicaConnectionStrings";

    /// <summary>
    /// Registers SQL Server (MSSQL) UDAL services and <see cref="MssqlProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddMssql(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddMssql(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers SQL Server (MSSQL) UDAL services using <see cref="MssqlProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddMssql(
        this IServiceCollection services,
        Action<MssqlProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddMssql(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        MssqlProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, MssqlProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseMssql.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IMssqlFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.MssqlConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.MssqlConnectionString.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.MssqlConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.MssqlConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new MssqlFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }

    /// <summary>
    /// Opt-in extension that attaches one or more SQL Server Read Replicas (or Always On AG
    /// <c>ApplicationIntent=ReadOnly</c> listeners) to an already-registered <see cref="IMssqlFactoryWrapper"/>
    /// and exposes <see cref="IMssqlReadFactoryWrapper"/>.
    /// </summary>
    public static IServiceCollection AddMssqlReadReplicas(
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
            string? configured = configuration?.ResolveConfigValue(EApplicationConfiguration.MssqlReadReplicaConnectionStrings)
                                 ?? EApplicationConfiguration.MssqlReadReplicaConnectionStrings.GetAppSettingConfig()
                                 ?? Environment.GetEnvironmentVariable(ReadReplicaConfigKey);
            ReadReplicaDiRegistrationHelper.TryPopulateFromDelimitedConfig(options, configured);
        }

        return ReadReplicaDiRegistrationHelper.DecorateWithReadReplicas<
            IMssqlFactoryWrapper,
            IMssqlReadFactoryWrapper,
            ReadReplicaMssqlFactoryWrapper>(
            services,
            EDb.Mssql,
            options,
            (sp, endpoint, connNum) => new MssqlDriverFactory(
                option: new MssqlConnectOption().SetConnectionString(endpoint.ConnectionString),
                poolStore: poolStore ?? sp.GetService<IObjectPoolStore>(),
                connectionNumber: connNum > 0 ? connNum : DefaultConnectionNumber),
            (primary, executor) => new ReadReplicaMssqlFactoryWrapper(primary, executor));
    }
}
