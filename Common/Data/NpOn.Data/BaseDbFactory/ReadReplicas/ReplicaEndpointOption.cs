namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Configuration for a single read-replica endpoint attached to a <see cref="ReplicaPoolRouter"/>.
/// </summary>
public sealed class ReplicaEndpointOption
{
    /// <summary>
    /// Connection string targeting the read-replica node (or read-only routing listener).
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Relative traffic weight used when <see cref="DbReadReplicaOptions.LoadBalancePolicy"/> is
    /// <c>WeightedRoundRobin</c>. Clamped to at least 1.
    /// </summary>
    public int Weight { get; set; } = 1;

    /// <summary>
    /// Optional per-replica connection pool limit override. Falls back to
    /// <see cref="DbReadReplicaOptions.DefaultReplicaConnectionNumber"/> when null.
    /// </summary>
    public int? ConnectionNumber { get; set; }

    /// <summary>
    /// Optional human-readable label for diagnostics and health snapshots.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Initializes an empty <see cref="ReplicaEndpointOption"/>.
    /// </summary>
    public ReplicaEndpointOption()
    {
    }

    /// <summary>
    /// Initializes a <see cref="ReplicaEndpointOption"/> with connection string and optional weight/name.
    /// </summary>
    public ReplicaEndpointOption(
        string connectionString,
        int weight = 1,
        int? connectionNumber = null,
        string? name = null)
    {
        ConnectionString = connectionString;
        Weight = weight;
        ConnectionNumber = connectionNumber;
        Name = name;
    }
}
