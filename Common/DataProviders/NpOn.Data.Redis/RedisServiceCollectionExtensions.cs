using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering Redis UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class RedisServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers Redis UDAL services and <see cref="RedisProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddRedis(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddRedis(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers Redis UDAL services using <see cref="RedisProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddRedis(
        this IServiceCollection services,
        Action<RedisProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddRedis(configure);
        return services;
    }

    internal static void RegisterCore(IServiceCollection services, RedisProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, RedisProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        services.TryAddSingleton<IRedisFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.RedisConnectString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.RedisConnectString.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.RedisConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.RedisConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            _ = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new RedisFactoryWrapper(
                resolvedConnection ?? string.Empty,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
