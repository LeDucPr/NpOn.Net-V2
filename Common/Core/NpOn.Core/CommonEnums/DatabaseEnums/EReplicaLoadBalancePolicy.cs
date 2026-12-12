using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

/// <summary>
/// Load-balancing algorithm used by the Read-Replica pool router to select a healthy replica node.
/// </summary>
public enum EReplicaLoadBalancePolicy : byte
{
    /// <summary>
    /// Lock-free uniform round-robin across healthy replicas.
    /// </summary>
    [Display(Name = "RoundRobin")]
    RoundRobin = 0,

    /// <summary>
    /// Lock-free weighted round-robin based on configured replica weights.
    /// </summary>
    [Display(Name = "WeightedRoundRobin")]
    WeightedRoundRobin = 1,

    /// <summary>
    /// Routes to the healthy replica with the lowest active in-flight query count.
    /// </summary>
    [Display(Name = "LeastActive")]
    LeastActive = 2
}
