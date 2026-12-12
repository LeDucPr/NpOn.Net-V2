using Common.Applications.ApplicationsExtensions.NpOn.MssqlAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for SQL Server (MSSQL).
/// </summary>
public static class NpOnMssqlDbBuilderExtensions
{
    /// <summary>
    /// Registers the SQL Server (MSSQL) UDAL provider and <see cref="IMssqlFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddMssql(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        MssqlServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new MssqlProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the SQL Server (MSSQL) UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddMssql(
        this INpOnDbBuilder builder,
        Action<MssqlProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new MssqlProviderOptions();
        configure(options);
        MssqlServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString: false);
        return builder;
    }

    /// <summary>
    /// Attaches one or more SQL Server Read Replicas to an already-registered <see cref="IMssqlFactoryWrapper"/>.
    /// </summary>
    public static INpOnDbBuilder AddMssqlReadReplicas(
        this INpOnDbBuilder builder,
        Action<DbReadReplicaOptions>? configure = null,
        IObjectPoolStore? poolStore = null,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddMssqlReadReplicas(configure, poolStore, configuration);
        return builder;
    }
}
