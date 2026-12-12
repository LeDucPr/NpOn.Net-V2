using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.Neo4jAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering Neo4j UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class Neo4JServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers Neo4j UDAL services and <see cref="Neo4jProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddNeo4J(
        this IServiceCollection services,
        string? connectionString = null,
        string? databaseName = null,
        int? connectionNumber = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddNeo4j(options =>
        {
            options.ConnectionString = connectionString;
            options.DatabaseName = databaseName;
            options.ConnectionNumber = connectionNumber;
        }, enforceAppToggleWhenNoConnectionString: true);
        return services;
    }

    /// <summary>
    /// Registers Neo4j UDAL services and <see cref="Neo4jProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddNeo4j(
        this IServiceCollection services,
        string? connectionString = null,
        string? databaseName = null,
        int? connectionNumber = null)
    {
        return services.AddNeo4J(connectionString, databaseName, connectionNumber);
    }

    /// <summary>
    /// Registers Neo4j UDAL services using <see cref="Neo4jProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddNeo4j(
        this IServiceCollection services,
        Action<Neo4jProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddNeo4j(configure);
        return services;
    }

    /// <summary>
    /// Compatibility alias for <see cref="AddNeo4j(IServiceCollection, Action{Neo4jProviderOptions})"/>.
    /// </summary>
    public static IServiceCollection AddNeo4J(
        this IServiceCollection services,
        Action<Neo4jProviderOptions> configure)
    {
        return services.AddNeo4j(configure);
    }

    internal static void RegisterCore(
        IServiceCollection services,
        Neo4jProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, Neo4jProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseNeo4j.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<INeo4JFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.Neo4jConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.Neo4jConnectionString.GetAppSettingConfig();

            string? resolvedDatabase = !string.IsNullOrWhiteSpace(options.DatabaseName)
                ? options.DatabaseName
                : config?.ResolveConfigValue(EApplicationConfiguration.Neo4jDatabaseName)
                  ?? EApplicationConfiguration.Neo4jDatabaseName.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.Neo4jConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.Neo4jConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            _ = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new Neo4JFactoryWrapper(
                openConnectString: resolvedConnection ?? string.Empty,
                databaseName: resolvedDatabase ?? "neo4j",
                connectionNumber: finalConnectionNumber,
                isUseCaching: options.IsUseCaching);
        });
    }
}
