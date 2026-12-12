using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Point-in-time diagnostic health snapshot for a single replica slot inside <see cref="ReplicaPoolRouter"/>.
/// </summary>
public readonly record struct ReplicaSlotHealthSnapshot(
    int SlotIndex,
    string Name,
    int Weight,
    long ActiveConnections,
    int ConsecutiveFailures,
    bool IsHealthy,
    DateTime? UnhealthyUntilUtc);

/// <summary>
/// Lock-free, zero-allocation read-replica pool router with circuit-breaker health tracking
/// and automatic fallback to Primary.
/// </summary>
public sealed class ReplicaPoolRouter : IAsyncDisposable
{
    /// <summary>
    /// Sentinel slot index indicating execution was routed to Primary (fallback or non-read).
    /// </summary>
    public const int PrimarySlotIndex = -1;

    private const int MinWeight = 1;
    private const int MaxWeightPerReplica = 100;
    private const int MinFailureThreshold = 1;
    private const int MinCooldownSeconds = 1;

    private sealed class ReplicaSlot
    {
        public readonly IDbDriverFactory Factory;
        public readonly string Name;
        public readonly int Weight;
        public long ActiveCount;
        public int ConsecutiveFailures;
        public long UnhealthyUntilUtcTicks;

        public ReplicaSlot(IDbDriverFactory factory, string name, int weight)
        {
            Factory = factory;
            Name = name;
            Weight = weight;
        }
    }

    private readonly ReplicaSlot[] _slots;
    private readonly int[] _weightedTable;
    private readonly EReplicaLoadBalancePolicy _policy;
    private readonly bool _fallbackToPrimary;
    private readonly int _failureThreshold;
    private readonly long _unhealthyCooldownTicks;
    private readonly Func<long> _utcNowTicksProvider;
    private int _cursor = -1;

    /// <summary>
    /// Number of configured replica pools managed by this router.
    /// </summary>
    public int ReplicaCount => _slots.Length;

    /// <summary>
    /// Active load-balancing policy for healthy replica selection.
    /// </summary>
    public EReplicaLoadBalancePolicy LoadBalancePolicy => _policy;

    /// <summary>
    /// Indicates whether read queries automatically fall back to Primary when all replicas are unhealthy.
    /// </summary>
    public bool FallbackToPrimaryOnFailure => _fallbackToPrimary;

    /// <summary>
    /// Initializes a new <see cref="ReplicaPoolRouter"/> with pre-built replica factories.
    /// </summary>
    public ReplicaPoolRouter(
        IReadOnlyList<(IDbDriverFactory Factory, string Name, int Weight)> replicas,
        EReplicaLoadBalancePolicy loadBalancePolicy = EReplicaLoadBalancePolicy.RoundRobin,
        bool fallbackToPrimaryOnFailure = true,
        int failureThresholdBeforeCircuitOpen = DbReadReplicaOptions.DefaultFailureThreshold,
        int unhealthyCooldownSeconds = DbReadReplicaOptions.DefaultUnhealthyCooldownSeconds,
        Func<long>? utcNowTicksProvider = null)
    {
        ArgumentNullException.ThrowIfNull(replicas);

        _policy = loadBalancePolicy;
        _fallbackToPrimary = fallbackToPrimaryOnFailure;
        _failureThreshold = Math.Max(MinFailureThreshold, failureThresholdBeforeCircuitOpen);
        _unhealthyCooldownTicks = TimeSpan.FromSeconds(Math.Max(MinCooldownSeconds, unhealthyCooldownSeconds)).Ticks;
        _utcNowTicksProvider = utcNowTicksProvider ?? (() => DateTime.UtcNow.Ticks);

        _slots = new ReplicaSlot[replicas.Count];
        int totalWeight = 0;
        for (int i = 0; i < replicas.Count; i++)
        {
            var entry = replicas[i];
            ArgumentNullException.ThrowIfNull(entry.Factory);
            int clampedWeight = Math.Clamp(entry.Weight, MinWeight, MaxWeightPerReplica);
            string slotName = string.IsNullOrWhiteSpace(entry.Name) ? $"replica-{i}" : entry.Name;
            _slots[i] = new ReplicaSlot(entry.Factory, slotName, clampedWeight);
            totalWeight += clampedWeight;
        }

        if (totalWeight > 0)
        {
            _weightedTable = new int[totalWeight];
            int pos = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                int w = _slots[i].Weight;
                for (int k = 0; k < w; k++)
                {
                    _weightedTable[pos++] = i;
                }
            }
        }
        else
        {
            _weightedTable = [];
        }
    }

    /// <summary>
    /// Selects a healthy replica factory using lock-free O(N) / O(1) logic with zero heap allocation.
    /// Returns <c>null</c> and <paramref name="slotIndex"/> = <see cref="PrimarySlotIndex"/> when the caller
    /// should execute on Primary (non-read access mode, no replicas configured, or all replicas open with fallback enabled).
    /// </summary>
    public IDbDriverFactory? SelectReplicaFactory(EDbAccessMode accessMode, out int slotIndex)
        => SelectReplicaFactory(accessMode, excludedSlotMask: 0UL, out slotIndex);

    /// <summary>
    /// Selects a healthy replica factory skipping any slot indices marked in <paramref name="excludedSlotMask"/>.
    /// Zero heap allocation, lock-free.
    /// </summary>
    public IDbDriverFactory? SelectReplicaFactory(
        EDbAccessMode accessMode,
        ulong excludedSlotMask,
        out int slotIndex)
    {
        if (accessMode != EDbAccessMode.Read || _slots.Length == 0)
        {
            slotIndex = PrimarySlotIndex;
            return null;
        }

        long nowTicks = _utcNowTicksProvider();

        int selected = _policy switch
        {
            EReplicaLoadBalancePolicy.WeightedRoundRobin => SelectWeightedRoundRobin(nowTicks, excludedSlotMask),
            EReplicaLoadBalancePolicy.LeastActive => SelectLeastActive(nowTicks, excludedSlotMask),
            _ => SelectRoundRobin(nowTicks, excludedSlotMask)
        };

        if (selected >= 0)
        {
            slotIndex = selected;
            return _slots[selected].Factory;
        }

        if (_fallbackToPrimary)
        {
            slotIndex = PrimarySlotIndex;
            return null;
        }

        // Half-open recovery probe: pick the non-disposed, non-excluded slot whose cooldown expires soonest.
        int bestHalfOpen = PrimarySlotIndex;
        long earliestCooldown = long.MaxValue;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (IsExcluded(i, excludedSlotMask))
                continue;

            ReplicaSlot slot = _slots[i];
            if (slot.Factory.IsDisposed)
                continue;

            long until = Volatile.Read(ref slot.UnhealthyUntilUtcTicks);
            if (until < earliestCooldown)
            {
                earliestCooldown = until;
                bestHalfOpen = i;
            }
        }

        if (bestHalfOpen >= 0)
        {
            slotIndex = bestHalfOpen;
            return _slots[bestHalfOpen].Factory;
        }

        slotIndex = PrimarySlotIndex;
        return null;
    }

    /// <summary>
    /// Increments the active in-flight counter for the given replica slot.
    /// </summary>
    public void EnterSlot(int slotIndex)
    {
        if ((uint)slotIndex < (uint)_slots.Length)
        {
            Interlocked.Increment(ref _slots[slotIndex].ActiveCount);
        }
    }

    /// <summary>
    /// Decrements the active in-flight counter for the given replica slot.
    /// </summary>
    public void ExitSlot(int slotIndex)
    {
        if ((uint)slotIndex < (uint)_slots.Length)
        {
            Interlocked.Decrement(ref _slots[slotIndex].ActiveCount);
        }
    }

    /// <summary>
    /// Records a successful execution on a replica slot, closing its circuit breaker immediately.
    /// </summary>
    public void RecordSuccess(int slotIndex)
    {
        if ((uint)slotIndex >= (uint)_slots.Length)
            return;

        ReplicaSlot slot = _slots[slotIndex];
        if (Volatile.Read(ref slot.ConsecutiveFailures) != 0)
            Volatile.Write(ref slot.ConsecutiveFailures, 0);
        if (Volatile.Read(ref slot.UnhealthyUntilUtcTicks) != 0)
            Volatile.Write(ref slot.UnhealthyUntilUtcTicks, 0);
    }

    /// <summary>
    /// Records a connection/transient failure on a replica slot and opens its circuit breaker once
    /// consecutive failures reach the configured threshold.
    /// </summary>
    public void RecordFailure(int slotIndex)
    {
        if ((uint)slotIndex >= (uint)_slots.Length)
            return;

        ReplicaSlot slot = _slots[slotIndex];
        int failures = Interlocked.Increment(ref slot.ConsecutiveFailures);
        if (failures >= _failureThreshold)
        {
            long openUntil = _utcNowTicksProvider() + _unhealthyCooldownTicks;
            Volatile.Write(ref slot.UnhealthyUntilUtcTicks, openUntil);
        }
    }

    /// <summary>
    /// Returns a diagnostic snapshot of every replica slot's health and active load.
    /// </summary>
    public ReplicaSlotHealthSnapshot[] GetHealthSnapshot()
    {
        long nowTicks = _utcNowTicksProvider();
        var snapshots = new ReplicaSlotHealthSnapshot[_slots.Length];
        for (int i = 0; i < _slots.Length; i++)
        {
            ReplicaSlot slot = _slots[i];
            long untilTicks = Volatile.Read(ref slot.UnhealthyUntilUtcTicks);
            bool healthy = !slot.Factory.IsDisposed && untilTicks <= nowTicks;
            snapshots[i] = new ReplicaSlotHealthSnapshot(
                SlotIndex: i,
                Name: slot.Name,
                Weight: slot.Weight,
                ActiveConnections: Volatile.Read(ref slot.ActiveCount),
                ConsecutiveFailures: Volatile.Read(ref slot.ConsecutiveFailures),
                IsHealthy: healthy,
                UnhealthyUntilUtc: untilTicks > nowTicks ? new DateTime(untilTicks, DateTimeKind.Utc) : null);
        }

        return snapshots;
    }

    private int SelectRoundRobin(long nowTicks, ulong excludedSlotMask)
    {
        int count = _slots.Length;
        int start = (int)((uint)Interlocked.Increment(ref _cursor) % (uint)count);

        for (int offset = 0; offset < count; offset++)
        {
            int idx = (start + offset) % count;
            if (!IsExcluded(idx, excludedSlotMask) && IsSlotHealthy(_slots[idx], nowTicks))
                return idx;
        }

        return PrimarySlotIndex;
    }

    private int SelectWeightedRoundRobin(long nowTicks, ulong excludedSlotMask)
    {
        int tableLen = _weightedTable.Length;
        if (tableLen == 0)
            return PrimarySlotIndex;

        int preferredIdx = _weightedTable[(int)((uint)Interlocked.Increment(ref _cursor) % (uint)tableLen)];
        if (!IsExcluded(preferredIdx, excludedSlotMask) && IsSlotHealthy(_slots[preferredIdx], nowTicks))
            return preferredIdx;

        // Preferred replica is unhealthy or excluded: fall through remaining healthy slots in deterministic ring order.
        int count = _slots.Length;
        for (int offset = 1; offset < count; offset++)
        {
            int candidate = (preferredIdx + offset) % count;
            if (!IsExcluded(candidate, excludedSlotMask) && IsSlotHealthy(_slots[candidate], nowTicks))
                return candidate;
        }

        return PrimarySlotIndex;
    }

    private int SelectLeastActive(long nowTicks, ulong excludedSlotMask)
    {
        int count = _slots.Length;
        int start = (int)((uint)Interlocked.Increment(ref _cursor) % (uint)count);
        int bestIdx = PrimarySlotIndex;
        long bestActive = long.MaxValue;

        for (int offset = 0; offset < count; offset++)
        {
            int idx = (start + offset) % count;
            if (IsExcluded(idx, excludedSlotMask))
                continue;

            ReplicaSlot slot = _slots[idx];
            if (!IsSlotHealthy(slot, nowTicks))
                continue;

            long active = Volatile.Read(ref slot.ActiveCount);
            if (active < bestActive)
            {
                bestActive = active;
                bestIdx = idx;
                if (active == 0)
                    break;
            }
        }

        return bestIdx;
    }

    private static bool IsExcluded(int slotIndex, ulong excludedSlotMask)
        => slotIndex >= 0 && slotIndex < 64 && ((excludedSlotMask & (1UL << slotIndex)) != 0UL);

    private static bool IsSlotHealthy(ReplicaSlot slot, long nowTicks)
        => !slot.Factory.IsDisposed && Volatile.Read(ref slot.UnhealthyUntilUtcTicks) <= nowTicks;

    public async ValueTask DisposeAsync()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Factory is IAsyncDisposable asyncDisposable)
            {
                try
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore disposal errors during shutdown.
                }
            }
            else if (_slots[i].Factory is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch
                {
                    // Ignore disposal errors during shutdown.
                }
            }
        }
    }
}
