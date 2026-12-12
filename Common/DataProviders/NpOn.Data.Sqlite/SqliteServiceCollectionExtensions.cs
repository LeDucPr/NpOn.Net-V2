using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.SqliteAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering SQLite UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class SqliteServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 8;

    /// <summary>
    /// Registers SQLite UDAL services and <see cref="SqliteProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddSqlite(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddSqlite(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers SQLite UDAL services using <see cref="SqliteProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddSqlite(
        this IServiceCollection services,
        Action<SqliteProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddSqlite(configure);
        return services;
    }

    internal static void RegisterCore(IServiceCollection services, SqliteProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, SqliteProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        services.TryAddSingleton<ISqliteFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.SqliteConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.SqliteConnectionString.GetAppSettingConfig()
                  ?? "Data Source=:memory:";

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.SqliteConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new SqliteFactoryWrapper(
                resolvedConnection,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
