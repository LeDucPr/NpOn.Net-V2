using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for PostgreSQL.
/// </summary>
public static class NpOnPostgresDbBuilderExtensions
{
    /// <summary>
    /// Registers the PostgreSQL UDAL provider and <see cref="IPostgresFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddPostgres(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PostgresServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new PostgresProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the PostgreSQL UDAL provider and <see cref="IPostgresFactoryWrapper"/> using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddPostgres(
        this INpOnDbBuilder builder,
        Action<PostgresProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new PostgresProviderOptions();
        configure(options);
        PostgresServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString: false);
        return builder;
    }

    /// <summary>
    /// Attaches one or more PostgreSQL Read Replicas to an already-registered <see cref="IPostgresFactoryWrapper"/>.
    /// </summary>
    public static INpOnDbBuilder AddPostgresReadReplicas(
        this INpOnDbBuilder builder,
        Action<DbReadReplicaOptions>? configure = null,
        IObjectPoolStore? poolStore = null,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddPostgresReadReplicas(configure, poolStore, configuration);
        return builder;
    }
}
