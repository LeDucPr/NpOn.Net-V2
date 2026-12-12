using Common.Extensions.NpOn.BaseDbFactory.Broadcasts;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using Common.Infrastructures.NpOn.RedisExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;

/// <summary>
/// Dependency injection extensions for registering Redis pub/sub broadcast services.
/// </summary>
public static class RedisBroadcastServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IRedisBroadcastFactoryWrapper"/> and the specified <see cref="BaseRedisBroadcastHandler"/> types.
    /// </summary>
    public static IServiceCollection AddRedisBroadcast(
        this IServiceCollection services,
        string? connectionString = null,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (handlerTypes != null)
        {
            foreach (Type type in handlerTypes)
            {
                services.TryAddSingleton(type);
                services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(BaseRedisBroadcastHandler), type));
            }
        }

        services.TryAddSingleton<IRedisBroadcastFactoryWrapper>(provider =>
        {
            IConfiguration? config = provider.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(connectionString)
                ? connectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.RedisConnectString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.RedisConnectString.GetAppSettingConfig();

            INpOnConnectOption connectOption = new RedisConnectOption()
                .SetConnectionString(resolvedConnection ?? string.Empty);
            var factoryWrapper = new RedisBroadcastFactoryWrapper(connectOption);

            BaseRedisBroadcastHandler[] handlers = provider.GetServices<BaseRedisBroadcastHandler>().ToArray();
            foreach (BaseRedisBroadcastHandler handler in handlers)
            {
                factoryWrapper += handler;
            }

            // Always build factory even when HandlerCount == 0 so publisher-only nodes initialize PublishAsync.
            if (factoryWrapper != null &&
                !factoryWrapper.BuildFactory(out string? errorString) &&
                !string.IsNullOrEmpty(errorString))
            {
                ILogger? logger = provider.GetService<ILoggerFactory>()
                    ?.CreateLogger(typeof(RedisBroadcastServiceCollectionExtensions).FullName!);
                logger?.LogWarning("Redis broadcast subscription initialization reported an issue: {Error}", errorString);
            }

            return factoryWrapper!;
        });

        return services;
    }
}
