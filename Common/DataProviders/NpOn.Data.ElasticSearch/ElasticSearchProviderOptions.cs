using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;

namespace Common.Applications.ApplicationsExtensions.NpOn.ElasticSearchAppExtUse;

/// <summary>
/// Configuration options for registering ElasticSearch UDAL services.
/// </summary>
public sealed record ElasticSearchProviderOptions
{
    /// <summary>
    /// Gets or sets whether ElasticSearch registration is enabled. Defaults to <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the explicit ElasticSearch connection string. When provided, takes precedence over configuration fallback.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of pooled connections. Defaults to 100 when omitted or non-positive.
    /// </summary>
    public int? ConnectionNumber { get; set; }

    /// <summary>
    /// Gets or sets an optional <see cref="IObjectPoolStore"/> reference (retained for provider registration parity).
    /// </summary>
    public IObjectPoolStore? PoolStore { get; set; }

    /// <summary>
    /// Gets or sets whether the factory wrapper is added to the internal wrapper cache. Defaults to <c>true</c>.
    /// </summary>
    public bool IsUseCaching { get; set; } = true;
}
