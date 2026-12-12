using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;

namespace Common.Applications.ApplicationsExtensions.NpOn.CassandraAppExtUse;

/// <summary>
/// Configuration options for registering Cassandra / ScyllaDB UDAL services.
/// </summary>
public sealed record CassandraProviderOptions
{
    /// <summary>
    /// Gets or sets whether Cassandra / ScyllaDB registration is enabled. Defaults to <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the target CQL keyspace.
    /// </summary>
    public string? Keyspace { get; set; }

    /// <summary>
    /// Gets or sets the comma- or semicolon-delimited Cassandra / ScyllaDB contact points.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets explicit contact addresses. Derived from <see cref="ConnectionString"/> when omitted.
    /// </summary>
    public string[]? ContactAddresses { get; set; }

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
