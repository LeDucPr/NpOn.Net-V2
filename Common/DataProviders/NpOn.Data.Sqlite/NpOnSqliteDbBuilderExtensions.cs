using Common.Applications.ApplicationsExtensions.NpOn.SqliteAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for SQLite.
/// </summary>
public static class NpOnSqliteDbBuilderExtensions
{
    /// <summary>
    /// Registers the SQLite UDAL provider and <see cref="ISqliteFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddSqlite(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        SqliteServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new SqliteProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the SQLite UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddSqlite(
        this INpOnDbBuilder builder,
        Action<SqliteProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new SqliteProviderOptions();
        configure(options);
        SqliteServiceCollectionExtensions.RegisterCore(builder.Services, options);
        return builder;
    }
}
