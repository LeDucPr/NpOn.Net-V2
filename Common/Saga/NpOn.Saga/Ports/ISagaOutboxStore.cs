namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Persistent store port for claiming, recovering, and acknowledging Transactional Outbox rows.
/// Implemented by provider packages such as <c>NpOn.Saga.Postgres</c>.
/// </summary>
public interface ISagaOutboxStore
{
    /// <summary>
    /// Recovers stale <c>PROCESSING</c> claims whose leases exceeded <paramref name="staleSeconds"/>.
    /// </summary>
    Task<int> RecoverStaleClaimsAsync(int staleSeconds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims a causal head-of-line batch of pending outbox rows for publication.
    /// </summary>
    Task<IReadOnlyList<SagaOutboxRecord>> ClaimPendingBatchAsync(
        int batchSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Drains rows in <c>PENDING_DLQ</c> state through <paramref name="dlqPublisher"/> and transitions acknowledged rows to <c>DEAD_LETTER</c>.
    /// </summary>
    Task<IReadOnlyList<SagaOutboxRecord>> DrainPendingDlqAsync(
        int batchSize,
        Func<SagaOutboxRecord, CancellationToken, Task<bool>> dlqPublisher,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a claimed outbox row as <c>PUBLISHED</c>.
    /// </summary>
    Task MarkPublishedAsync(long outboxId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a claimed outbox row as transiently <c>FAILED</c> with an incremented retry count.
    /// </summary>
    Task MarkTransientFailureAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a claimed outbox row as <c>DEAD_LETTER</c> after confirmed DLQ publication.
    /// </summary>
    Task MarkDeadLetterAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a claimed outbox row as <c>PENDING_DLQ</c> when the broker DLQ is temporarily unavailable.
    /// </summary>
    Task MarkPendingDlqAsync(
        long outboxId,
        int nextRetryCount,
        string errorMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases a claimed causal follower row back to <c>NEW</c> after an earlier row for the same entity key failed.
    /// </summary>
    Task ReleaseCausalFollowerAsync(long outboxId, CancellationToken cancellationToken = default);
}
