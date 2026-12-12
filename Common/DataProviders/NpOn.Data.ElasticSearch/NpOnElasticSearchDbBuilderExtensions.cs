using Common.Applications.ApplicationsExtensions.NpOn.ElasticSearchAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.ElasticSearchFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for ElasticSearch.
/// </summary>
public static class NpOnElasticSearchDbBuilderExtensions
{
    /// <summary>
    /// Registers the ElasticSearch UDAL provider and <see cref="IElasticSearchFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddElasticSearch(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        ElasticSearchServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new ElasticSearchProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the ElasticSearch UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddElasticSearch(
        this INpOnDbBuilder builder,
        Action<ElasticSearchProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new ElasticSearchProviderOptions();
        configure(options);
        ElasticSearchServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString: false);
        return builder;
    }
}
