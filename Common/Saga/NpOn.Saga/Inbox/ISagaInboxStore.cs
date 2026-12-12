using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Configuration options for Transactional Inbox causality and dead-letter handling.
/// </summary>
public sealed class SagaInboxOptions
{
    public int MaxRetryBeforeDeadLetter { get; set; } = 3;
}

/// <summary>
/// Engine-neutral envelope describing an incoming event for Transactional Inbox idempotency and causality checks.
/// </summary>
public sealed record SagaInboxEnvelope(
    string EntityType,
    string EntityKey,
    string MessageId,
    long PreVersion,
    long PostVersion,
    string PayloadJson);

/// <summary>
/// Result returned by <see cref="ISagaInboxStore"/> after evaluating and applying an inbox message.
/// </summary>
public sealed record SagaInboxProcessOutcome(
    ESagaInboxProcessingResult Result,
    EErrorCode? ErrorCode,
    long? DlqId,
    long CurrentAppliedVersion,
    string? Reason);

/// <summary>
/// Engine-neutral Transactional Inbox store port enforcing strict causal ordering,
/// 64-bit <c>key_hash</c> collision protection, bounded retry quarantine, and DLQ replay.
/// </summary>
public interface ISagaInboxStore
{
    /// <summary>
    /// Evaluates causal ordering and idempotency for <paramref name="envelope"/> and invokes
    /// <paramref name="applyMutationAsync"/> atomically when the transition is applied.
    /// </summary>
    Task<SagaInboxProcessOutcome> ProcessAsync(
        SagaInboxEnvelope envelope,
        Func<CancellationToken, Task>? applyMutationAsync = null,
        int? maxRetries = null,
        bool allowQuarantinedGapFill = false,
        CancellationToken ct = default);

    /// <summary>
    /// Replays a dead-lettered inbox record once causal prerequisites are satisfied.
    /// </summary>
    Task<SagaInboxProcessOutcome> ReplayDeadLetterAsync(
        long dlqId,
        Func<string, CancellationToken, Task>? applyMutationAsync = null,
        CancellationToken ct = default);
}
