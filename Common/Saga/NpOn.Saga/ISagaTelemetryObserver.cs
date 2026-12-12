using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Strongly-typed Saga lifecycle stages emitted to external observability sinks without coupling NpOn.Saga to any transport.
/// </summary>
public enum ESagaTelemetryStage : short
{
    [Display(Name = "Commit Succeeded")]
    CommitSucceeded = 1,

    [Display(Name = "OCC Conflict")]
    OccConflict = 2,

    [Display(Name = "Outbox Enqueued")]
    OutboxEnqueued = 3,

    [Display(Name = "Outbox Published")]
    OutboxPublished = 4,

    [Display(Name = "Outbox Transient Failure")]
    OutboxTransientFailure = 5,

    [Display(Name = "Outbox Dead Letter")]
    OutboxDeadLetter = 6,

    [Display(Name = "Inbox Applied")]
    InboxApplied = 7,

    [Display(Name = "Inbox Duplicate Dropped")]
    InboxDuplicateDropped = 8,

    [Display(Name = "Inbox Conflict Rejected")]
    InboxConflictRejected = 9,

    [Display(Name = "Inbox Dead Letter")]
    InboxDeadLetter = 10,

    [Display(Name = "Inbox Replayed")]
    InboxReplayed = 11,

    [Display(Name = "Merge Delta Audited")]
    MergeDeltaAudited = 12,

    [Display(Name = "Audit Sink Outage")]
    AuditSinkOutage = 13
}

/// <summary>
/// Allocation-light snapshot of a Saga lifecycle telemetry event correlated by W3C TraceId and CorrelationId.
/// </summary>
public readonly record struct SagaTelemetryEvent(
    ESagaTelemetryStage Stage,
    string EntityType,
    string CompositeKey,
    string OperationName,
    Guid SagaId,
    string? TraceId,
    string? CorrelationId,
    bool IsSuccess,
    bool IsWarning,
    double DurationMs,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? Summary = null,
    int AffectedRows = 0);

/// <summary>
/// Pure telemetry port for NpOn.Saga. Implementations (e.g., TrackerSagaTelemetryObserver) are wired at the Composition Root.
/// </summary>
public interface ISagaTelemetryObserver
{
    string? CurrentTraceId { get; }
    string? CurrentCorrelationId { get; }
    void Observe(in SagaTelemetryEvent telemetryEvent);
}
