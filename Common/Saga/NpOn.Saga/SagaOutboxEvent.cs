using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Descriptor for an event to be written atomically into <c>public.saga_outbox</c>
/// within the same PostgreSQL transaction as the domain mutation.
/// </summary>
public sealed class SagaOutboxEvent
{
    public Guid SagaId { get; init; } = IndexerMode.CreateSagaId();
    public string EntityType { get; init; } = "unknown";
    public string EntityKey { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public string PayloadJson { get; init; } = "{}";
    public long PreVersion { get; init; }
    public long PostVersion { get; init; } = 1;
    public long? SequenceNumber { get; init; }

    public long KeyHash => SagaKeyHasher.Hash64(EntityKey.AsSpan());
}

/// <summary>
/// Materialized row claimed from <c>public.saga_outbox</c> by <see cref="SagaOutboxRelayWorker"/>.
/// </summary>
public sealed class SagaOutboxRecord
{
    public long OutboxId { get; set; }
    public Guid SagaId { get; set; }
    public string EntityType { get; set; } = "unknown";
    public long KeyHash { get; set; }
    public string EntityKey { get; set; } = string.Empty;
    public long PreVersion { get; set; }
    public long PostVersion { get; set; }
    public long SequenceNumber { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = ESagaOutboxStatus.New.ToDbStatus();
    public int RetryCount { get; set; }
    public DateTime CreatedAt { get; set; }
}
