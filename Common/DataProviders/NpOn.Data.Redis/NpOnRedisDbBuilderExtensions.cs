using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for Redis.
/// </summary>
public static class NpOnRedisDbBuilderExtensions
{
    /// <summary>
    /// Registers the Redis UDAL provider and <see cref="IRedisFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddRedis(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        RedisServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new RedisProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the Redis UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddRedis(
        this INpOnDbBuilder builder,
        Action<RedisProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new RedisProviderOptions();
        configure(options);
        RedisServiceCollectionExtensions.RegisterCore(builder.Services, options);
        return builder;
    }

    /// <summary>
    /// Registers Redis pub/sub broadcast services on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddRedisBroadcast(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddRedisBroadcast(connectionString, handlerTypes);
        return builder;
    }
}
