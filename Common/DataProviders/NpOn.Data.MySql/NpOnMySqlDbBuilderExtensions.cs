using Common.Applications.ApplicationsExtensions.NpOn.MySqlAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for MySQL.
/// </summary>
public static class NpOnMySqlDbBuilderExtensions
{
    /// <summary>
    /// Registers the MySQL UDAL provider and <see cref="IMySqlFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddMySql(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        MySqlServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new MySqlProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the MySQL UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddMySql(
        this INpOnDbBuilder builder,
        Action<MySqlProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new MySqlProviderOptions();
        configure(options);
        MySqlServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString: false);
        return builder;
    }

    /// <summary>
    /// Attaches one or more MySQL Read Replicas to an already-registered <see cref="IMySqlFactoryWrapper"/>.
    /// </summary>
    public static INpOnDbBuilder AddMySqlReadReplicas(
        this INpOnDbBuilder builder,
        Action<DbReadReplicaOptions>? configure = null,
        IObjectPoolStore? poolStore = null,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddMySqlReadReplicas(configure, poolStore, configuration);
        return builder;
    }
}
