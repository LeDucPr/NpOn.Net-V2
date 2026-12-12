using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Outcome returned by an <see cref="ISagaAuditSink"/> flush operation.
/// </summary>
public sealed record SagaAuditSinkResult(
    bool Status,
    EErrorCode? ErrorCode = null,
    string? ErrorMessage = null,
    Exception? Exception = null);

/// <summary>
/// Persistence sink port for draining <see cref="SagaAuditChannel"/> batches into a durable audit store.
/// Implemented by provider packages such as <c>NpOn.Saga.Postgres</c> and <c>NpOn.Saga.ClickHouse</c>.
/// </summary>
public interface ISagaAuditSink
{
    /// <summary>
    /// Gets the human-readable sink name used in logs and telemetry.
    /// </summary>
    string SinkName { get; }

    /// <summary>
    /// Gets a value indicating whether this sink is the primary system-of-record audit sink.
    /// Primary sink failures front-requeue the batch into the retry buffer.
    /// </summary>
    bool IsPrimary => true;

    /// <summary>
    /// Gets a value indicating whether secondary archival failures should fail open without throwing.
    /// </summary>
    bool IsFailOpen => false;

    /// <summary>
    /// Gets a value indicating whether this sink is enabled for flushing.
    /// </summary>
    bool IsEnabled => true;

    /// <summary>
    /// Gets the target table name for telemetry and diagnostic messages.
    /// </summary>
    string TargetTableName => string.Empty;

    /// <summary>
    /// Flushes a non-empty batch of audit records to the underlying store.
    /// </summary>
    Task<SagaAuditSinkResult> FlushBatchAsync(
        IReadOnlyList<SagaEntityAudit> batch,
        CancellationToken cancellationToken = default);
}
