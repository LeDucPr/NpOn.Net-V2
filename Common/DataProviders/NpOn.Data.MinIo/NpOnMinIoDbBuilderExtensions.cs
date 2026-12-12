using Common.Applications.ApplicationsExtensions.NpOn.MinIoAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.MinIoFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for MinIO.
/// </summary>
public static class NpOnMinIoDbBuilderExtensions
{
    /// <summary>
    /// Registers the MinIO UDAL provider and <see cref="IMinIoFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddMinIo(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        MinIoServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new MinIoProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the MinIO UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddMinIo(
        this INpOnDbBuilder builder,
        Action<MinIoProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new MinIoProviderOptions();
        configure(options);
        MinIoServiceCollectionExtensions.RegisterCore(builder.Services, options);
        return builder;
    }
}
