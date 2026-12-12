using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Opt-in configuration for attaching read-replica pools to an existing primary UDAL database wrapper.
/// </summary>
public sealed class DbReadReplicaOptions
{
    /// <summary>
    /// Default connection pool size per replica when <see cref="ReplicaEndpointOption.ConnectionNumber"/> is omitted.
    /// </summary>
    public const int DefaultConnectionCount = 50;

    /// <summary>
    /// Default consecutive transport failures required before opening a replica's circuit breaker.
    /// </summary>
    public const int DefaultFailureThreshold = 3;

    /// <summary>
    /// Default cooldown window (seconds) before a tripped replica is re-probed (half-open).
    /// </summary>
    public const int DefaultUnhealthyCooldownSeconds = 15;

    /// <summary>
    /// Ordered list of read-replica endpoints to load-balance pure read queries across.
    /// </summary>
    public List<ReplicaEndpointOption> Replicas { get; set; } = [];

    /// <summary>
    /// Load-balancing strategy across healthy replicas. Defaults to <see cref="EReplicaLoadBalancePolicy.RoundRobin"/>.
    /// </summary>
    public EReplicaLoadBalancePolicy LoadBalancePolicy { get; set; } = EReplicaLoadBalancePolicy.RoundRobin;

    /// <summary>
    /// When <c>true</c> (default), read queries automatically fall back to the primary pool if all replicas are unhealthy.
    /// </summary>
    public bool FallbackToPrimaryOnFailure { get; set; } = true;

    /// <summary>
    /// Number of consecutive connection/transient failures before marking a replica unhealthy.
    /// </summary>
    public int FailureThresholdBeforeCircuitOpen { get; set; } = DefaultFailureThreshold;

    /// <summary>
    /// Duration in seconds a tripped replica stays bypassed before allowing a half-open retry.
    /// </summary>
    public int UnhealthyCooldownSeconds { get; set; } = DefaultUnhealthyCooldownSeconds;

    /// <summary>
    /// Default connection pool size for each replica factory.
    /// </summary>
    public int DefaultReplicaConnectionNumber { get; set; } = DefaultConnectionCount;

    /// <summary>
    /// Adds a read-replica endpoint fluently.
    /// </summary>
    public DbReadReplicaOptions AddReplica(
        string connectionString,
        int weight = 1,
        int? connectionNumber = null,
        string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        Replicas.Add(new ReplicaEndpointOption(connectionString, weight, connectionNumber, name));
        return this;
    }
}
