using System.Collections.Concurrent;
using Confluent.Kafka;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Receivers;

/// <summary>
/// Thread-safe contiguous high-watermark offset tracker per Kafka TopicPartition.
/// Guarantees that committed offsets NEVER advance past an in-flight or failed lower offset,
/// preventing silent data loss when messages complete out of order under concurrent consumption.
/// </summary>
public sealed class KafkaPartitionOffsetTracker
{
    private sealed class PartitionState
    {
        public readonly Lock SyncLock = new();
        // offset -> isCompleted
        public readonly SortedDictionary<long, bool> Offsets = new();
        public long HighestContiguousCompleted = -1;
    }

    private readonly ConcurrentDictionary<TopicPartition, PartitionState> _partitions = new();

    /// <summary>
    /// Registers an offset as in-flight when consumed from Kafka.
    /// Must be called on the consume thread in offset order before dispatching concurrent processing.
    /// </summary>
    public void Track(TopicPartition partition, long offset)
    {
        var state = _partitions.GetOrAdd(partition, static _ => new PartitionState());
        lock (state.SyncLock)
        {
            state.Offsets.TryAdd(offset, false);
        }
    }

    /// <summary>
    /// Marks an offset as completed and advances the contiguous high-watermark as far as possible.
    /// Returns true and outputs the highest contiguous completed offset (the consumer should store/commit offset + 1).
    /// Returns false if a lower offset in the same partition is still pending or failed.
    /// </summary>
    public bool TryMarkCompleted(TopicPartition partition, long offset, out long highestContiguousOffset)
    {
        highestContiguousOffset = -1;
        if (!_partitions.TryGetValue(partition, out var state))
            return false;

        lock (state.SyncLock)
        {
            if (!state.Offsets.ContainsKey(offset))
                return false;

            state.Offsets[offset] = true;

            bool advanced = false;
            while (state.Offsets.Count > 0)
            {
                using var enumerator = state.Offsets.GetEnumerator();
                if (!enumerator.MoveNext())
                    break;

                var first = enumerator.Current;
                if (!first.Value)
                    break;

                long completedOffset = first.Key;
                state.Offsets.Remove(completedOffset);
                state.HighestContiguousCompleted = completedOffset;
                highestContiguousOffset = completedOffset;
                advanced = true;
            }

            return advanced;
        }
    }

    /// <summary>
    /// Returns the current highest contiguous completed offset for the given partition, or null if none yet.
    /// </summary>
    public long? GetHighestContiguousCompleted(TopicPartition partition)
    {
        if (!_partitions.TryGetValue(partition, out var state))
            return null;

        lock (state.SyncLock)
        {
            return state.HighestContiguousCompleted >= 0 ? state.HighestContiguousCompleted : null;
        }
    }

    /// <summary>
    /// Returns the number of tracked (in-flight or waiting-for-gap) offsets in a partition.
    /// </summary>
    public int GetPendingCount(TopicPartition partition)
    {
        if (!_partitions.TryGetValue(partition, out var state))
            return 0;

        lock (state.SyncLock)
        {
            return state.Offsets.Count;
        }
    }

    /// <summary>
    /// Clears tracked state for revoked/lost partitions.
    /// </summary>
    public void ResetPartition(TopicPartition partition)
    {
        _partitions.TryRemove(partition, out _);
    }

    public void Clear()
    {
        _partitions.Clear();
    }
}
