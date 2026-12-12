using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class SagaAuditFlushOptions
{
    public bool Enabled { get; set; } = true;
    public int FlushIntervalMs { get; set; } = 50;
    public int MaxBatchSize { get; set; } = 500;
    public bool SkipNoOpAudits { get; set; } = true;
    public bool EnableClickHouseArchival { get; set; } = false;
    public bool ClickHouseFailOpen { get; set; } = true;
    public string AuditTableName { get; set; } = "public.saga_entity_audit";
    public string ClickHouseAuditTableName { get; set; } = "saga_entity_audit";
}

public sealed record SagaAuditFlushResult(
    bool Status,
    EErrorCode? ErrorCode,
    int FlushedCount,
    int BufferedCount,
    string? ErrorMessage = null);

/// <summary>
/// Non-blocking background worker that drains <see cref="SagaAuditChannel"/> and streams records
/// into registered <see cref="ISagaAuditSink"/> implementations (primary system-of-record sink first,
/// followed by optional secondary analytical sinks).
/// On primary sink failure, preserves strict chronological order by front-requeuing failed batches
/// via <see cref="LinkedList{T}.AddFirst"/> and emits <see cref="EErrorCode.AuditSinkPartialFailure"/> (534).
/// </summary>
public sealed class SagaAuditFlushWorker : BackgroundService
{
    private readonly SagaAuditChannel _auditChannel;
    private readonly IReadOnlyList<ISagaAuditSink> _sinks;
    private readonly SagaAuditFlushOptions _options;
    private readonly ILogger<SagaAuditFlushWorker>? _logger;
    private readonly ISagaTelemetryObserver? _telemetryObserver;
    private readonly LinkedList<SagaEntityAudit> _retryBuffer = new();

    public int RetryBufferCount => _retryBuffer.Count;

    public SagaAuditFlushWorker(
        SagaAuditChannel auditChannel,
        IEnumerable<ISagaAuditSink> sinks,
        SagaAuditFlushOptions? options = null,
        ILogger<SagaAuditFlushWorker>? logger = null,
        ISagaTelemetryObserver? telemetryObserver = null)
    {
        _auditChannel = auditChannel ?? throw new ArgumentNullException(nameof(auditChannel));
        ArgumentNullException.ThrowIfNull(sinks);
        _sinks = sinks.Where(static s => s != null).ToArray();
        _options = options ?? new SagaAuditFlushOptions();
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(_options.AuditTableName, nameof(SagaAuditFlushOptions.AuditTableName));
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(_options.ClickHouseAuditTableName, nameof(SagaAuditFlushOptions.ClickHouseAuditTableName));
        _logger = logger;
        _telemetryObserver = telemetryObserver;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger?.LogInformation("SagaAuditFlushWorker is disabled by configuration.");
            return;
        }

        if (_sinks.Count == 0)
        {
            _logger?.LogWarning("SagaAuditFlushWorker has no ISagaAuditSink registered; worker exiting.");
            return;
        }

        int flushIntervalMs = Math.Max(10, _options.FlushIntervalMs);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool hasData = _retryBuffer.Count > 0 || await WaitForBatchOrTimeoutAsync(flushIntervalMs, stoppingToken).ConfigureAwait(false);
                if (hasData)
                {
                    var result = await FlushOnceWithResultAsync(stoppingToken).ConfigureAwait(false);
                    if (!result.Status)
                    {
                        await Task.Delay(Math.Max(100, flushIntervalMs), stoppingToken).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "SagaAuditFlushWorker encountered an unexpected error; backing off.");
                try
                {
                    await Task.Delay(Math.Max(100, flushIntervalMs), stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        await FlushPendingWithResultAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<SagaAuditFlushResult> FlushPendingWithResultAsync(CancellationToken cancellationToken = default)
    {
        int totalFlushed = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var batch = DrainNextBatch(Math.Max(1, _options.MaxBatchSize));
            if (batch.Count == 0)
            {
                return new SagaAuditFlushResult(
                    Status: true,
                    ErrorCode: null,
                    FlushedCount: totalFlushed,
                    BufferedCount: _retryBuffer.Count);
            }

            var stepResult = await FlushBatchInternalAsync(batch, cancellationToken).ConfigureAwait(false);
            if (!stepResult.Status)
            {
                return new SagaAuditFlushResult(
                    Status: false,
                    ErrorCode: stepResult.ErrorCode,
                    FlushedCount: totalFlushed,
                    BufferedCount: _retryBuffer.Count,
                    ErrorMessage: stepResult.ErrorMessage);
            }

            totalFlushed += stepResult.FlushedCount;
        }

        return new SagaAuditFlushResult(
            Status: true,
            ErrorCode: null,
            FlushedCount: totalFlushed,
            BufferedCount: _retryBuffer.Count);
    }

    public async Task<SagaAuditFlushResult> FlushOnceWithResultAsync(CancellationToken cancellationToken = default)
    {
        var batch = DrainNextBatch(Math.Max(1, _options.MaxBatchSize));
        if (batch.Count == 0)
        {
            return new SagaAuditFlushResult(
                Status: true,
                ErrorCode: null,
                FlushedCount: 0,
                BufferedCount: _retryBuffer.Count);
        }

        return await FlushBatchInternalAsync(batch, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> FlushPendingAsync(CancellationToken cancellationToken = default)
    {
        var res = await FlushPendingWithResultAsync(cancellationToken).ConfigureAwait(false);
        return res.FlushedCount;
    }

    private List<SagaEntityAudit> DrainNextBatch(int maxBatchSize)
    {
        var batch = new List<SagaEntityAudit>(Math.Min(maxBatchSize, 64));

        // Drain front of _retryBuffer first to preserve chronological ordering across outages.
        while (batch.Count < maxBatchSize && _retryBuffer.First != null)
        {
            var node = _retryBuffer.First;
            _retryBuffer.RemoveFirst();
            if (node.Value != null)
            {
                batch.Add(node.Value);
            }
        }

        while (batch.Count < maxBatchSize && _auditChannel.Reader.TryRead(out var msgBatch))
        {
            if (msgBatch?.Audits == null || msgBatch.Audits.Count == 0)
                continue;

            for (int i = 0; i < msgBatch.Audits.Count; i++)
            {
                var audit = msgBatch.Audits[i];
                if (audit == null)
                    continue;
                if (_options.SkipNoOpAudits && audit.IsNoOp)
                    continue;

                batch.Add(audit);
            }
        }

        return batch;
    }

    private async Task<SagaAuditFlushResult> FlushBatchInternalAsync(
        List<SagaEntityAudit> batch,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
            return new SagaAuditFlushResult(true, null, 0, _retryBuffer.Count);

        long startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        var representative = batch[0];
        string? traceId = ResolveTraceId();
        string correlationId = ResolveCorrelationId(representative.SagaId);

        var primarySinks = _sinks.Where(static s => s.IsPrimary && s.IsEnabled).ToArray();
        var secondarySinks = _sinks.Where(static s => !s.IsPrimary && s.IsEnabled).ToArray();

        if (primarySinks.Length == 0 && secondarySinks.Length == 0)
        {
            RequeueFront(batch);
            ObserveAuditTelemetry(
                ESagaTelemetryStage.AuditSinkOutage,
                representative,
                traceId,
                correlationId,
                isSuccess: false,
                isWarning: true,
                startTimestamp,
                errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                errorMessage: "No enabled ISagaAuditSink is configured.",
                summary: $"Table={_options.AuditTableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                affectedRows: 0);

            return new SagaAuditFlushResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                FlushedCount: 0,
                BufferedCount: _retryBuffer.Count,
                ErrorMessage: "No enabled ISagaAuditSink is configured.");
        }

        for (int i = 0; i < primarySinks.Length; i++)
        {
            var primarySink = primarySinks[i];
            string tableName = string.IsNullOrWhiteSpace(primarySink.TargetTableName)
                ? _options.AuditTableName
                : primarySink.TargetTableName;

            try
            {
                var sinkResult = await primarySink.FlushBatchAsync(batch, cancellationToken).ConfigureAwait(false);
                if (sinkResult == null || !sinkResult.Status)
                {
                    RequeueFront(batch);
                    string msg = sinkResult?.ErrorMessage ?? $"{primarySink.SinkName} audit sink returned failed status.";
                    _logger?.LogWarning(
                        "SagaAuditFlushWorker ({ErrorCode}): {SinkName} failed for {Count} audit records; front-requeued ({BufferedCount} buffered): {Error}",
                        (int)EErrorCode.AuditSinkPartialFailure, primarySink.SinkName, batch.Count, _retryBuffer.Count, msg);

                    ObserveAuditTelemetry(
                        ESagaTelemetryStage.AuditSinkOutage,
                        representative,
                        traceId,
                        correlationId,
                        isSuccess: false,
                        isWarning: true,
                        startTimestamp,
                        errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                        errorMessage: msg,
                        summary: $"Table={tableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                        affectedRows: 0);

                    return new SagaAuditFlushResult(
                        Status: false,
                        ErrorCode: sinkResult?.ErrorCode ?? EErrorCode.AuditSinkPartialFailure,
                        FlushedCount: 0,
                        BufferedCount: _retryBuffer.Count,
                        ErrorMessage: msg);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                RequeueFront(batch);
                _logger?.LogWarning(ex,
                    "SagaAuditFlushWorker ({ErrorCode}): {SinkName} threw for {Count} audit records; front-requeued ({BufferedCount} buffered).",
                    (int)EErrorCode.AuditSinkPartialFailure, primarySink.SinkName, batch.Count, _retryBuffer.Count);

                ObserveAuditTelemetry(
                    ESagaTelemetryStage.AuditSinkOutage,
                    representative,
                    traceId,
                    correlationId,
                    isSuccess: false,
                    isWarning: true,
                    startTimestamp,
                    errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                    errorMessage: ex.Message,
                    summary: $"Table={tableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                    affectedRows: 0);

                return new SagaAuditFlushResult(
                    Status: false,
                    ErrorCode: EErrorCode.AuditSinkPartialFailure,
                    FlushedCount: 0,
                    BufferedCount: _retryBuffer.Count,
                    ErrorMessage: ex.Message);
            }
        }

        // Secondary analytical/archival sinks (never re-queue into primary retry buffer)
        for (int i = 0; i < secondarySinks.Length; i++)
        {
            var secondarySink = secondarySinks[i];
            string tableName = string.IsNullOrWhiteSpace(secondarySink.TargetTableName)
                ? _options.ClickHouseAuditTableName
                : secondarySink.TargetTableName;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sinkResult = await secondarySink.FlushBatchAsync(batch, cancellationToken).ConfigureAwait(false);
                if (sinkResult == null || !sinkResult.Status)
                {
                    if (cancellationToken.IsCancellationRequested)
                        cancellationToken.ThrowIfCancellationRequested();

                    string errorDetail = sinkResult?.ErrorMessage
                        ?? sinkResult?.Exception?.Message
                        ?? $"{secondarySink.SinkName} archival returned failed status.";

                    ObserveAuditTelemetry(
                        ESagaTelemetryStage.AuditSinkOutage,
                        representative,
                        traceId,
                        correlationId,
                        isSuccess: false,
                        isWarning: true,
                        startTimestamp,
                        errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                        errorMessage: errorDetail,
                        summary: $"{secondarySink.SinkName}Archival; FailOpen={secondarySink.IsFailOpen}; Table={tableName}; Batch={batch.Count}",
                        affectedRows: 0);

                    if (!secondarySink.IsFailOpen)
                    {
                        throw new InvalidOperationException(
                            $"{secondarySink.SinkName} archival failed for table '{tableName}': {errorDetail}",
                            sinkResult?.Exception);
                    }

                    _logger?.LogWarning(
                        sinkResult?.Exception,
                        "SagaAuditFlushWorker: Optional {SinkName} archival returned non-success status for {Count} records (fail-open): {Error}",
                        secondarySink.SinkName, batch.Count, errorDetail);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                ObserveAuditTelemetry(
                    ESagaTelemetryStage.AuditSinkOutage,
                    representative,
                    traceId,
                    correlationId,
                    isSuccess: false,
                    isWarning: true,
                    startTimestamp,
                    errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                    errorMessage: ex.Message,
                    summary: $"{secondarySink.SinkName}Archival; FailOpen={secondarySink.IsFailOpen}; Table={tableName}; Batch={batch.Count}",
                    affectedRows: 0);

                if (!secondarySink.IsFailOpen)
                    throw;

                _logger?.LogDebug(ex,
                    "SagaAuditFlushWorker: Optional {SinkName} archival failed (fail-open).",
                    secondarySink.SinkName);
            }
        }

        ObserveAuditTelemetry(
            ESagaTelemetryStage.MergeDeltaAudited,
            representative,
            traceId,
            correlationId,
            isSuccess: true,
            isWarning: false,
            startTimestamp,
            errorCode: null,
            errorMessage: null,
            summary: $"Table={_options.AuditTableName}; Flushed={batch.Count}; Buffered={_retryBuffer.Count}",
            affectedRows: batch.Count);

        return new SagaAuditFlushResult(
            Status: true,
            ErrorCode: null,
            FlushedCount: batch.Count,
            BufferedCount: _retryBuffer.Count);
    }

    private void ObserveAuditTelemetry(
        ESagaTelemetryStage stage,
        SagaEntityAudit representative,
        string? traceId,
        string correlationId,
        bool isSuccess,
        bool isWarning,
        long startTimestamp,
        string? errorCode,
        string? errorMessage,
        string summary,
        int affectedRows)
    {
        _telemetryObserver?.Observe(new SagaTelemetryEvent(
            Stage: stage,
            EntityType: representative.ResolvedEntityType,
            CompositeKey: representative.CompositeKey,
            OperationName: FormatOperation(representative.OperationType),
            SagaId: representative.SagaId,
            TraceId: traceId,
            CorrelationId: correlationId,
            IsSuccess: isSuccess,
            IsWarning: isWarning,
            DurationMs: System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds,
            ErrorCode: errorCode,
            ErrorMessage: errorMessage,
            Summary: summary,
            AffectedRows: affectedRows));
    }

    private string? ResolveTraceId()
    {
        string? traceId = _telemetryObserver?.CurrentTraceId;
        if (!string.IsNullOrWhiteSpace(traceId))
            return traceId;

        var activity = System.Diagnostics.Activity.Current;
        return activity != null && activity.TraceId != default ? activity.TraceId.ToString() : null;
    }

    private string ResolveCorrelationId(Guid sagaId)
    {
        string? correlationId = _telemetryObserver?.CurrentCorrelationId;
        return !string.IsNullOrWhiteSpace(correlationId) ? correlationId : sagaId.ToString("D");
    }

    private void RequeueFront(List<SagaEntityAudit> batch)
    {
        for (int i = batch.Count - 1; i >= 0; i--)
        {
            _retryBuffer.AddFirst(batch[i]);
        }
    }

    public static string FormatOperation(EMergeClassification classification) => classification switch
    {
        EMergeClassification.Inserted => "INSERTED",
        EMergeClassification.Updated => "UPDATED",
        EMergeClassification.Deleted => "DELETED",
        EMergeClassification.Conflict => "CONFLICT",
        _ => "NOOP"
    };

    private async Task<bool> WaitForBatchOrTimeoutAsync(int timeoutMs, CancellationToken stoppingToken)
    {
        if (_auditChannel.Count > 0)
            return true;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeoutCts.CancelAfter(timeoutMs);

        try
        {
            return await _auditChannel.Reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
