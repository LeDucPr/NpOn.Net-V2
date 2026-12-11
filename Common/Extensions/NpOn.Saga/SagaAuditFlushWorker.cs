using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NpgsqlTypes;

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
/// into <c>public.saga_entity_audit</c> via <see cref="IPostgresFactoryWrapper.BinaryCopy"/>
/// (<c>NpgsqlBinaryImporter</c> with <c>NpgsqlDbType.Jsonb</c>).
/// On partial sink failure, preserves strict chronological order by front-requeuing failed batches
/// via <see cref="LinkedList{T}.AddFirst"/> and emits <see cref="EErrorCode.AuditSinkPartialFailure"/> (534).
/// </summary>
public sealed class SagaAuditFlushWorker : BackgroundService
{
    private static readonly string[] AuditColumns =
    [
        "saga_id",
        "entity_type",
        "key_hash",
        "composite_key",
        "operation",
        "from_version",
        "to_version",
        "changed_fields_json",
        "actor_id",
        "created_at"
    ];

    private static readonly NpgsqlDbType[] AuditColumnTypes =
    [
        NpgsqlDbType.Uuid,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Jsonb,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.TimestampTz
    ];

    private static readonly IReadOnlyDictionary<string, int> AuditColumnIndexMap = CreateAuditColumnIndexMap();
    private static readonly IReadOnlyDictionary<int, INpOnRowWrapper?> EmptyRowWrappers = new Dictionary<int, INpOnRowWrapper?>(0);

    private static Dictionary<string, int> CreateAuditColumnIndexMap()
    {
        var map = new Dictionary<string, int>(AuditColumns.Length, StringComparer.Ordinal);
        for (int i = 0; i < AuditColumns.Length; i++)
        {
            map[AuditColumns[i]] = i;
        }
        return map;
    }

    private sealed class SagaAuditTableWrapper(IReadOnlyList<object[]> rawData) : INpOnTableWrapper
    {
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => EmptyRowWrappers;
        public INpOnCollectionWrapper CollectionWrappers =>
            throw new NotSupportedException("SagaAuditTableWrapper supports fast-path NameToIndexMap and RawData only.");
        public IReadOnlyDictionary<string, int>? NameToIndexMap => AuditColumnIndexMap;
        public IReadOnlyList<object[]>? RawData => rawData;
    }

    private readonly SagaAuditChannel _auditChannel;
    private readonly IPostgresFactoryWrapper? _postgresFactory;
    private readonly IClickHouseFactoryWrapper? _clickHouseFactory;
    private readonly SagaAuditFlushOptions _options;
    private readonly ILogger<SagaAuditFlushWorker>? _logger;
    private readonly ISagaTelemetryObserver? _telemetryObserver;
    private readonly LinkedList<SagaEntityAudit> _retryBuffer = new();

    public int RetryBufferCount => _retryBuffer.Count;

    public SagaAuditFlushWorker(
        SagaAuditChannel auditChannel,
        IPostgresFactoryWrapper? postgresFactory = null,
        IClickHouseFactoryWrapper? clickHouseFactory = null,
        SagaAuditFlushOptions? options = null,
        ILogger<SagaAuditFlushWorker>? logger = null,
        ISagaTelemetryObserver? telemetryObserver = null)
    {
        _auditChannel = auditChannel ?? throw new ArgumentNullException(nameof(auditChannel));
        _postgresFactory = postgresFactory;
        _clickHouseFactory = clickHouseFactory;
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

        if (_postgresFactory == null)
        {
            _logger?.LogWarning("SagaAuditFlushWorker has no IPostgresFactoryWrapper registered; worker exiting.");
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

        // 1. Drain front of _retryBuffer first to preserve chronological ordering across outages
        while (batch.Count < maxBatchSize && _retryBuffer.First != null)
        {
            var node = _retryBuffer.First;
            _retryBuffer.RemoveFirst();
            if (node.Value != null)
            {
                batch.Add(node.Value);
            }
        }

        // 2. Drain remaining capacity from SagaAuditChannel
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

        if (_postgresFactory == null)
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
                errorMessage: "IPostgresFactoryWrapper is not configured.",
                summary: $"Table={_options.AuditTableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                affectedRows: 0);

            return new SagaAuditFlushResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                FlushedCount: 0,
                BufferedCount: _retryBuffer.Count,
                ErrorMessage: "IPostgresFactoryWrapper is not configured.");
        }

        var rows = new object?[batch.Count][];
        for (int i = 0; i < batch.Count; i++)
        {
            var a = batch[i];
            string op = FormatOperation(a.OperationType);
            DateTime utcCreated = a.CreatedAt.Kind == DateTimeKind.Utc
                ? a.CreatedAt
                : a.CreatedAt.ToUniversalTime();

            rows[i] =
            [
                a.SagaId,
                a.ResolvedEntityType,
                a.KeyHash,
                a.CompositeKey,
                op,
                a.FromVersion,
                a.ToVersion,
                string.IsNullOrWhiteSpace(a.ChangedFieldsJson) ? DBNull.Value : a.ChangedFieldsJson,
                string.IsNullOrWhiteSpace(a.ActorId) ? "system" : a.ActorId,
                utcCreated
            ];
        }

        try
        {
            using var pgResult = await _postgresFactory.BinaryCopy(
                _options.AuditTableName,
                AuditColumns,
                rows,
                AuditColumnTypes,
                cancellationToken).ConfigureAwait(false);

            if (pgResult == null || !pgResult.Status)
            {
                RequeueFront(batch);
                _logger?.LogWarning(
                    "SagaAuditFlushWorker ({ErrorCode}): PostgreSQL BinaryCopy failed for {Count} audit records; front-requeued ({BufferedCount} buffered).",
                    (int)EErrorCode.AuditSinkPartialFailure, batch.Count, _retryBuffer.Count);

                ObserveAuditTelemetry(
                    ESagaTelemetryStage.AuditSinkOutage,
                    representative,
                    traceId,
                    correlationId,
                    isSuccess: false,
                    isWarning: true,
                    startTimestamp,
                    errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                    errorMessage: "PostgreSQL BinaryCopy returned failed status.",
                    summary: $"Table={_options.AuditTableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                    affectedRows: 0);

                return new SagaAuditFlushResult(
                    Status: false,
                    ErrorCode: EErrorCode.AuditSinkPartialFailure,
                    FlushedCount: 0,
                    BufferedCount: _retryBuffer.Count,
                    ErrorMessage: "PostgreSQL BinaryCopy returned failed status.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            RequeueFront(batch);
            _logger?.LogWarning(ex,
                "SagaAuditFlushWorker ({ErrorCode}): PostgreSQL BinaryCopy threw for {Count} audit records; front-requeued ({BufferedCount} buffered).",
                (int)EErrorCode.AuditSinkPartialFailure, batch.Count, _retryBuffer.Count);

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
                summary: $"Table={_options.AuditTableName}; Batch={batch.Count}; Buffered={_retryBuffer.Count}",
                affectedRows: 0);

            return new SagaAuditFlushResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                FlushedCount: 0,
                BufferedCount: _retryBuffer.Count,
                ErrorMessage: ex.Message);
        }

        // Optional ClickHouse OLAP archival (fail-open: never re-queues into PG retry buffer)
        if (_options.EnableClickHouseArchival && _clickHouseFactory != null)
        {
            try
            {
                await ArchiveToClickHouseFailOpenAsync(batch, cancellationToken).ConfigureAwait(false);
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
                    summary: $"ClickHouseArchival; FailOpen={_options.ClickHouseFailOpen}; Table={_options.ClickHouseAuditTableName}; Batch={batch.Count}",
                    affectedRows: 0);

                if (!_options.ClickHouseFailOpen)
                    throw;

                _logger?.LogDebug(ex,
                    "SagaAuditFlushWorker: Optional ClickHouse archival failed (fail-open; PostgreSQL audit persisted).");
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

    private static string FormatOperation(EMergeClassification classification) => classification switch
    {
        EMergeClassification.Inserted => "INSERTED",
        EMergeClassification.Updated => "UPDATED",
        EMergeClassification.Deleted => "DELETED",
        EMergeClassification.Conflict => "CONFLICT",
        _ => "NOOP"
    };

    private async Task ArchiveToClickHouseFailOpenAsync(List<SagaEntityAudit> batch, CancellationToken cancellationToken)
    {
        if (_clickHouseFactory == null || batch.Count == 0)
            return;

        cancellationToken.ThrowIfCancellationRequested();

        var chRows = new object[batch.Count][];
        for (int i = 0; i < batch.Count; i++)
        {
            var a = batch[i];
            DateTime utcCreated = a.CreatedAt.Kind == DateTimeKind.Utc
                ? a.CreatedAt
                : a.CreatedAt.ToUniversalTime();

            chRows[i] =
            [
                a.SagaId,
                string.IsNullOrWhiteSpace(a.ResolvedEntityType) ? "unknown" : a.ResolvedEntityType,
                a.KeyHash,
                a.CompositeKey ?? string.Empty,
                FormatOperation(a.OperationType),
                a.FromVersion,
                a.ToVersion,
                string.IsNullOrWhiteSpace(a.ChangedFieldsJson) ? string.Empty : a.ChangedFieldsJson,
                string.IsNullOrWhiteSpace(a.ActorId) ? "system" : a.ActorId,
                utcCreated
            ];
        }

        var tableWrapper = new SagaAuditTableWrapper(chRows);
        using var chResult = await _clickHouseFactory
            .BulkCopy(tableWrapper, _options.ClickHouseAuditTableName, cancellationToken)
            .ConfigureAwait(false);

        if (chResult == null || !chResult.Status)
        {
            if (cancellationToken.IsCancellationRequested)
                cancellationToken.ThrowIfCancellationRequested();

            var wrapperResult = chResult as NpOnWrapperResult;
            string errorDetail = wrapperResult?.ErrorMessage
                ?? wrapperResult?.LastException?.Message
                ?? "ClickHouse BulkCopy returned failed status.";

            if (!_options.ClickHouseFailOpen)
            {
                throw new InvalidOperationException(
                    $"ClickHouse archival failed for table '{_options.ClickHouseAuditTableName}': {errorDetail}",
                    wrapperResult?.LastException);
            }

            _logger?.LogWarning(
                wrapperResult?.LastException,
                "SagaAuditFlushWorker: Optional ClickHouse archival returned non-success status for {Count} records (fail-open; PostgreSQL audit persisted): {Error}",
                batch.Count, errorDetail);

            ObserveAuditTelemetry(
                ESagaTelemetryStage.AuditSinkOutage,
                batch[0],
                ResolveTraceId(),
                ResolveCorrelationId(batch[0].SagaId),
                isSuccess: false,
                isWarning: true,
                System.Diagnostics.Stopwatch.GetTimestamp(),
                errorCode: EErrorCode.AuditSinkPartialFailure.ToString(),
                errorMessage: errorDetail,
                summary: $"ClickHouseArchival; FailOpen=true; Table={_options.ClickHouseAuditTableName}; Batch={batch.Count}",
                affectedRows: 0);
        }
    }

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
