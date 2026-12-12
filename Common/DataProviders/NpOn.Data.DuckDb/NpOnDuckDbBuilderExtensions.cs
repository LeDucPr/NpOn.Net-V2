using Common.Applications.ApplicationsExtensions.NpOn.DuckDbAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for DuckDB.
/// </summary>
public static class NpOnDuckDbBuilderExtensions
{
    /// <summary>
    /// Registers the DuckDB UDAL provider and <see cref="IDuckDbFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddDuckDb(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        DuckDbServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new DuckDbProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the DuckDB UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddDuckDb(
        this INpOnDbBuilder builder,
        Action<DuckDbProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new DuckDbProviderOptions();
        configure(options);
        DuckDbServiceCollectionExtensions.RegisterCore(builder.Services, options);
        return builder;
    }
}
