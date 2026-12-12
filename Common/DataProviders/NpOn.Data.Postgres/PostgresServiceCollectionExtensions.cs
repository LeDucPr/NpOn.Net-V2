using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering PostgreSQL UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class PostgresServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;
    private const string ReadReplicaConfigKey = "PostgresReadReplicaConnectionStrings";

    /// <summary>
    /// Registers PostgreSQL UDAL services and <see cref="PostgresProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddPostgres(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddPostgres(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers PostgreSQL UDAL services using <see cref="PostgresProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddPostgres(
        this IServiceCollection services,
        Action<PostgresProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddPostgres(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        PostgresProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, PostgresProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUsePostgres.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IPostgresFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.PostgresConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.PostgresConnectionString.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.PostgresConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.PostgresConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new PostgresFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }

    /// <summary>
    /// Opt-in extension that attaches one or more PostgreSQL Read Replicas to an already-registered
    /// <see cref="IPostgresFactoryWrapper"/> without modifying existing primary registration or business code.
    /// Also exposes <see cref="IPostgresReadFactoryWrapper"/> for compile-time read-only consumers.
    /// </summary>
    public static IServiceCollection AddPostgresReadReplicas(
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
            string? configured = configuration?.ResolveConfigValue(EApplicationConfiguration.PostgresReadReplicaConnectionStrings)
                                 ?? EApplicationConfiguration.PostgresReadReplicaConnectionStrings.GetAppSettingConfig()
                                 ?? Environment.GetEnvironmentVariable(ReadReplicaConfigKey);

            ReadReplicaDiRegistrationHelper.TryPopulateFromDelimitedConfig(options, configured);
        }

        return ReadReplicaDiRegistrationHelper.DecorateWithReadReplicas<
            IPostgresFactoryWrapper,
            IPostgresReadFactoryWrapper,
            ReadReplicaPostgresFactoryWrapper>(
            services,
            EDb.Postgres,
            options,
            (sp, endpoint, connNum) => new PostgresDriverFactory(
                option: new PostgresConnectOption().SetConnectionString(endpoint.ConnectionString),
                poolStore: poolStore ?? sp.GetService<IObjectPoolStore>(),
                connectionNumber: connNum > 0 ? connNum : DefaultConnectionNumber),
            (primary, executor) => new ReadReplicaPostgresFactoryWrapper(primary, executor));
    }

    /// <summary>
    /// Convenience overload attaching PostgreSQL Read Replicas directly from connection strings.
    /// </summary>
    public static IServiceCollection AddPostgresReadReplicas(
        this IServiceCollection services,
        IObjectPoolStore? poolStore,
        params string[] replicaConnectionStrings)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddPostgresReadReplicas(options =>
        {
            foreach (string conn in replicaConnectionStrings)
            {
                if (!string.IsNullOrWhiteSpace(conn))
                {
                    options.AddReplica(conn);
                }
            }
        }, poolStore);
    }
}
