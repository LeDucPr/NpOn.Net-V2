using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.MongoDbAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering MongoDB UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class MongoDbServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers MongoDB UDAL services and <see cref="MongoDbProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddMongoDb(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddMongoDb(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers MongoDB UDAL services using <see cref="MongoDbProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddMongoDb(
        this IServiceCollection services,
        Action<MongoDbProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddMongoDb(configure);
        return services;
    }

    internal static void RegisterCore(IServiceCollection services, MongoDbProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, MongoDbProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        services.TryAddSingleton<IMongoDbFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.MongoDbConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.MongoDbConnectionString.GetAppSettingConfig();

            string resolvedDatabase = !string.IsNullOrWhiteSpace(options.DatabaseName)
                ? options.DatabaseName
                : config?.ResolveConfigValue(EApplicationConfiguration.MongoDbDatabaseName)
                  ?? EApplicationConfiguration.MongoDbDatabaseName.GetAppSettingConfig()
                  ?? "np_on_db";

            string? resolvedCollection = !string.IsNullOrWhiteSpace(options.CollectionName)
                ? options.CollectionName
                : config?.ResolveConfigValue(EApplicationConfiguration.MongoDbCollectionName)
                  ?? EApplicationConfiguration.MongoDbCollectionName.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.MongoDbConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new MongoDbFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedDatabase,
                resolvedCollection,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
