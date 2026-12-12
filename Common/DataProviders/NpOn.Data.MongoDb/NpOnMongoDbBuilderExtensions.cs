using Common.Applications.ApplicationsExtensions.NpOn.MongoDbAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for MongoDB.
/// </summary>
public static class NpOnMongoDbBuilderExtensions
{
    /// <summary>
    /// Registers the MongoDB UDAL provider and <see cref="IMongoDbFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddMongoDb(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        MongoDbServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new MongoDbProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the MongoDB UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddMongoDb(
        this INpOnDbBuilder builder,
        Action<MongoDbProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new MongoDbProviderOptions();
        configure(options);
        MongoDbServiceCollectionExtensions.RegisterCore(builder.Services, options);
        return builder;
    }
}
