using Common.Applications.ApplicationsExtensions.NpOn.Neo4jAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Fluent <see cref="INpOnDbBuilder"/> registration extensions for Neo4j.
/// </summary>
public static class NpOnNeo4jDbBuilderExtensions
{
    /// <summary>
    /// Registers the Neo4j UDAL provider and <see cref="INeo4JFactoryWrapper"/> on <paramref name="builder"/>.
    /// </summary>
    public static INpOnDbBuilder AddNeo4j(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Neo4JServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new Neo4jProviderOptions
            {
                ConnectionString = connectionString,
                ConnectionNumber = connectionNumber,
                PoolStore = poolStore
            });
        return builder;
    }

    /// <summary>
    /// Registers the Neo4j UDAL provider with an explicit connection string and database name.
    /// </summary>
    public static INpOnDbBuilder AddNeo4j(
        this INpOnDbBuilder builder,
        string connectionString,
        string databaseName,
        int? connectionNumber = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Neo4JServiceCollectionExtensions.RegisterCore(
            builder.Services,
            new Neo4jProviderOptions
            {
                ConnectionString = connectionString,
                DatabaseName = databaseName,
                ConnectionNumber = connectionNumber
            });
        return builder;
    }

    /// <summary>
    /// Compatibility alias for <see cref="AddNeo4j(INpOnDbBuilder, string?, int?, IObjectPoolStore?)"/>.
    /// </summary>
    public static INpOnDbBuilder AddNeo4J(
        this INpOnDbBuilder builder,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        return builder.AddNeo4j(connectionString, connectionNumber, poolStore);
    }

    /// <summary>
    /// Registers the Neo4j UDAL provider using explicit options.
    /// </summary>
    public static INpOnDbBuilder AddNeo4j(
        this INpOnDbBuilder builder,
        Action<Neo4jProviderOptions> configure)
    {
        return builder.AddNeo4j(configure, enforceAppToggleWhenNoConnectionString: false);
    }

    /// <summary>
    /// Compatibility alias for <see cref="AddNeo4j(INpOnDbBuilder, Action{Neo4jProviderOptions})"/>.
    /// </summary>
    public static INpOnDbBuilder AddNeo4J(
        this INpOnDbBuilder builder,
        Action<Neo4jProviderOptions> configure)
    {
        return builder.AddNeo4j(configure);
    }

    internal static INpOnDbBuilder AddNeo4j(
        this INpOnDbBuilder builder,
        Action<Neo4jProviderOptions> configure,
        bool enforceAppToggleWhenNoConnectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new Neo4jProviderOptions();
        configure(options);
        Neo4JServiceCollectionExtensions.RegisterCore(
            builder.Services,
            options,
            enforceAppToggleWhenNoConnectionString);
        return builder;
    }
}
