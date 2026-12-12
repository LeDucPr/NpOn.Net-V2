using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;

namespace Common.Applications.ApplicationsExtensions.NpOn.MongoDbAppExtUse;

/// <summary>
/// Configuration options for registering MongoDB UDAL services.
/// </summary>
public sealed record MongoDbProviderOptions
{
    /// <summary>
    /// Gets or sets whether MongoDB registration is enabled. Defaults to <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the explicit MongoDB connection string. When provided, takes precedence over configuration fallback.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets the default MongoDB database name. Defaults to <c>np_on_db</c>.
    /// </summary>
    public string DatabaseName { get; set; } = "np_on_db";

    /// <summary>
    /// Gets or sets an optional default collection name.
    /// </summary>
    public string? CollectionName { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of pooled connections. Defaults to 100 when omitted or non-positive.
    /// </summary>
    public int? ConnectionNumber { get; set; }

    /// <summary>
    /// Gets or sets an optional <see cref="IObjectPoolStore"/> override.
    /// </summary>
    public IObjectPoolStore? PoolStore { get; set; }

    /// <summary>
    /// Gets or sets whether the factory wrapper is added to the internal wrapper cache. Defaults to <c>true</c>.
    /// </summary>
    public bool IsUseCaching { get; set; } = true;
}
