using Common.Applications.ApplicationsExtensions.NpOn.YugaByteAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for YugaByteDB (YSQL).
/// </summary>
public static class NpOnYugaByteDbBuilderExtensions
{
    /// <summary>
    /// Registers the YugaByteDB UDAL provider and <see cref="IYugaByteFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddYugaByte(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        YugaByteServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new YugaByteProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Compatibility alias for <see cref="AddYugaByte(INpOnDbBuilder, string?, int?, IObjectPoolStore?)"/>.
    /// </summary>
    public static INpOnDbBuilder AddYugaBytePg(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        return builder.AddYugaByte(connectionString, connectionNumber, poolStore);
    }

    /// <summary>
    /// Registers the YugaByteDB UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddYugaByte(
        this INpOnDbBuilder builder,
        Action<YugaByteProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new YugaByteProviderOptions();
        configure(options);
        YugaByteServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString: false);
        return builder;
    }
}
