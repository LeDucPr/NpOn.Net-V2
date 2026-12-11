using Common.Extensions.NpOn.Saga;
using Microsoft.AspNetCore.Http;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Clean adapter connecting NpOn.Saga's pure ISagaTelemetryObserver port into Tracker's 3-partition bounded channel,
/// preserving exact W3C TraceId and CorrelationId correlation across Saga commits, OCC conflicts, Outbox, Inbox, and MERGE Audits.
/// </summary>
public sealed class TrackerSagaTelemetryObserver : ISagaTelemetryObserver
{
    private readonly ITrackerLogPublisher _publisher;
    private readonly TrackerPipelineOptions _options;
    private readonly TrackerClientMetrics _metrics;

    public TrackerSagaTelemetryObserver(
        ITrackerLogPublisher publisher,
        TrackerPipelineOptions options,
        TrackerClientMetrics metrics)
    {
        _publisher = publisher;
        _options = options;
        _metrics = metrics;
    }

    public string? CurrentTraceId => TraceContext.CurrentTraceId;
    public string? CurrentCorrelationId => TraceContext.CurrentCorrelationId;

    public void Observe(in SagaTelemetryEvent telemetryEvent)
    {
        if (!_options.Enabled)
            return;

        string stageName = telemetryEvent.Stage.ToString();
        _metrics.TrackSagaEvent(stageName);

        var (severity, level, logTypes) = ClassifyStage(telemetryEvent);
        if (severity != ETrackerPipelineSeverity.Normal)
            _metrics.TrackAppLog(severity);

        string traceId = !string.IsNullOrWhiteSpace(telemetryEvent.TraceId)
            ? telemetryEvent.TraceId
            : TraceContext.CurrentTraceId;
        if (string.IsNullOrWhiteSpace(traceId))
            traceId = TraceContext.GenerateTraceId();

        string correlationId = !string.IsNullOrWhiteSpace(telemetryEvent.CorrelationId)
            ? telemetryEvent.CorrelationId
            : TraceContext.CurrentCorrelationId;
        if (string.IsNullOrWhiteSpace(correlationId))
            correlationId = traceId;

        string entity = string.IsNullOrWhiteSpace(telemetryEvent.EntityType) ? "UnknownEntity" : telemetryEvent.EntityType;
        string op = string.IsNullOrWhiteSpace(telemetryEvent.OperationName) ? stageName : telemetryEvent.OperationName;
        int statusCode = telemetryEvent.IsSuccess
            ? StatusCodes.Status200OK
            : (telemetryEvent.Stage is ESagaTelemetryStage.OccConflict or ESagaTelemetryStage.InboxConflictRejected
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status500InternalServerError);

        var record = new TrackerTelemetryRecord
        {
            EventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Level = level,
            Source = "NpOn.Saga",
            Message = $"Saga.{stageName} [{entity}] key={telemetryEvent.CompositeKey} op={op} rows={telemetryEvent.AffectedRows} ({telemetryEvent.DurationMs:F2} ms)",
            TrackerLogTypes = logTypes,
            Attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["saga.stage"] = stageName,
                ["saga.id"] = telemetryEvent.SagaId.ToString(),
                ["saga.entity_type"] = entity,
                ["saga.composite_key"] = SensitiveDataMasker.Truncate(telemetryEvent.CompositeKey, TrackerPipelineConstants.MaxAttributeValueLength),
                ["saga.affected_rows"] = telemetryEvent.AffectedRows.ToString()
            },
            TraceId = traceId,
            CorrelationId = correlationId,
            ServiceName = _options.ServiceName,
            ActionName = $"Saga.{stageName}.{entity}",
            Category = telemetryEvent.Stage == ESagaTelemetryStage.MergeDeltaAudited
                ? ETrackerPipelineCategory.DbCommand
                : ETrackerPipelineCategory.DomainEvent,
            SeverityBucket = severity,
            IsSuccess = telemetryEvent.IsSuccess,
            HasWarning = telemetryEvent.IsWarning,
            StatusCode = statusCode,
            DurationMs = telemetryEvent.DurationMs,
            QueryCode = op,
            ErrorCode = telemetryEvent.ErrorCode ?? string.Empty,
            ErrorMessage = SensitiveDataMasker.MaskPayload(telemetryEvent.ErrorMessage, null, TrackerPipelineConstants.MaxErrorMessageLength),
            InputPayload = SensitiveDataMasker.MaskPayload(telemetryEvent.Summary, null, TrackerPipelineConstants.MaxInputPayloadLength),
            OutputSummary = SensitiveDataMasker.Truncate(
                $"Stage={stageName}; SagaId={telemetryEvent.SagaId}; Rows={telemetryEvent.AffectedRows}",
                TrackerPipelineConstants.MaxOutputSummaryLength),
            ClientIp = TraceContext.CurrentClientIp,
            AccountId = TraceContext.CurrentAccountId,
            ProcessUid = telemetryEvent.SagaId != Guid.Empty ? telemetryEvent.SagaId.ToString() : TraceContext.CurrentProcessUid
        };

        _publisher.TryPublish(record);
    }

    private static (ETrackerPipelineSeverity, ETrackerPipelineLogLevel, ETrackerPipelineLogType[]) ClassifyStage(
        in SagaTelemetryEvent e)
    {
        if (!e.IsSuccess)
        {
            if (e.Stage is ESagaTelemetryStage.OccConflict
                or ESagaTelemetryStage.InboxConflictRejected
                or ESagaTelemetryStage.OutboxTransientFailure
                or ESagaTelemetryStage.AuditSinkOutage)
            {
                return (
                    ETrackerPipelineSeverity.Warning,
                    ETrackerPipelineLogLevel.Warning,
                    [ETrackerPipelineLogType.EventLog, ETrackerPipelineLogType.AuditLog, ETrackerPipelineLogType.TraceLog]);
            }

            return (
                ETrackerPipelineSeverity.Error,
                ETrackerPipelineLogLevel.Error,
                [ETrackerPipelineLogType.ErrorLog, ETrackerPipelineLogType.AuditLog, ETrackerPipelineLogType.TraceLog]);
        }

        if (e.IsWarning || e.Stage == ESagaTelemetryStage.InboxDuplicateDropped)
        {
            return (
                ETrackerPipelineSeverity.Warning,
                ETrackerPipelineLogLevel.Warning,
                [ETrackerPipelineLogType.EventLog, ETrackerPipelineLogType.AuditLog, ETrackerPipelineLogType.TraceLog]);
        }

        return (
            ETrackerPipelineSeverity.Normal,
            ETrackerPipelineLogLevel.Information,
            [ETrackerPipelineLogType.AuditLog, ETrackerPipelineLogType.TraceLog]);
    }
}
