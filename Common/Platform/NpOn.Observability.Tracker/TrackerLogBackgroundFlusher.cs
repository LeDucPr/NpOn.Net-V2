using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Background service that concurrently drains Error, Warning, and Normal channels in batches
/// and ships them to TrackerService via <see cref="ITrackerLogBatchShipper"/> with Circuit Breaker,
/// local NDJSON WAL fallback spooling, automatic recovery replay, and graceful shutdown draining.
/// </summary>
public sealed class TrackerLogBackgroundFlusher : BackgroundService
{
    private readonly TrackerLogChannelPublisher _publisher;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrackerLogBackgroundFlusher> _logger;
    private readonly TrackerPipelineOptions _options;
    private readonly ITelemetryFallbackSink? _fallbackSink;
    private readonly TrackerClientMetrics? _metrics;

    private int _consecutiveFailures;
    private long _circuitOpenUntilUtcTicks;

    public TrackerLogBackgroundFlusher(
        TrackerLogChannelPublisher publisher,
        IServiceScopeFactory scopeFactory,
        ILogger<TrackerLogBackgroundFlusher> logger,
        TrackerPipelineOptions? options = null,
        ITelemetryFallbackSink? fallbackSink = null,
        TrackerClientMetrics? metrics = null)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _publisher = publisher;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
        _fallbackSink = fallbackSink;
        _metrics = metrics;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
            return;

        PublishStartupMarker();

        Task errorLoop = RunPartitionLoopAsync(
            ETrackerPipelineSeverity.Error,
            TrackerPipelineConstants.ErrorBatchSize,
            TrackerPipelineConstants.ErrorFlushIntervalMs,
            stoppingToken);

        Task warningLoop = RunPartitionLoopAsync(
            ETrackerPipelineSeverity.Warning,
            TrackerPipelineConstants.WarningBatchSize,
            TrackerPipelineConstants.WarningFlushIntervalMs,
            stoppingToken);

        Task normalLoop = RunPartitionLoopAsync(
            ETrackerPipelineSeverity.Normal,
            TrackerPipelineConstants.NormalBatchSize,
            TrackerPipelineConstants.NormalFlushIntervalMs,
            stoppingToken);

        Task replayLoop = RunWalReplayLoopAsync(stoppingToken);

        await Task.WhenAll(errorLoop, warningLoop, normalLoop, replayLoop).ConfigureAwait(false);
    }

    private void PublishStartupMarker()
    {
        string traceId = TraceContext.GenerateTraceId();
        _publisher.TryPublish(new TrackerTelemetryRecord
        {
            EventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Level = ETrackerPipelineLogLevel.Information,
            Source = nameof(TrackerLogBackgroundFlusher),
            Message = $"Service {_options.ServiceName} started telemetry pipeline (WAL={_options.EnableWalFallback}).",
            TrackerLogTypes = [ETrackerPipelineLogType.EventLog, ETrackerPipelineLogType.TraceLog],
            TraceId = traceId,
            CorrelationId = TraceContext.GenerateCorrelationId(_options.CorrelationPrefix),
            ServiceName = _options.ServiceName,
            ActionName = "Service.Started",
            Category = ETrackerPipelineCategory.BackgroundJob,
            SeverityBucket = ETrackerPipelineSeverity.Normal,
            IsSuccess = true,
            StatusCode = StatusCodes.Status200OK
        });
    }

    private async Task RunPartitionLoopAsync(
        ETrackerPipelineSeverity severity,
        int maxBatchSize,
        int flushIntervalMs,
        CancellationToken stoppingToken)
    {
        ChannelReader<TrackerTelemetryRecord> reader = _publisher.GetReader(severity);
        var batch = new List<TrackerTelemetryRecord>(maxBatchSize);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                bool hasData = await reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false);
                if (!hasData)
                    break;

                batch.Clear();
                while (batch.Count < maxBatchSize && reader.TryRead(out var record))
                {
                    batch.Add(record);
                }

                if (batch.Count < maxBatchSize && flushIntervalMs > 0)
                {
                    await CoalesceBatchAsync(reader, batch, maxBatchSize, flushIntervalMs, stoppingToken)
                        .ConfigureAwait(false);
                }

                if (batch.Count > 0)
                {
                    await FlushBatchWithFallbackAsync(severity, batch, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown signal; drain remaining buffered items below.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TrackerLogBackgroundFlusher partition loop {Severity} terminated unexpectedly.", severity);
        }

        await DrainRemainingAsync(severity, reader, maxBatchSize).ConfigureAwait(false);
    }

    private async Task RunWalReplayLoopAsync(CancellationToken stoppingToken)
    {
        if (!_options.EnableWalFallback || _fallbackSink == null)
            return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(TrackerPipelineConstants.WalReplayIntervalSeconds), stoppingToken)
                    .ConfigureAwait(false);

                if (IsCircuitOpen())
                    continue;

                int replayed = await _fallbackSink.ReplayPendingAsync(
                    TryShipPrimaryGrpcAsync,
                    maxFilesPerCycle: 10,
                    cancellationToken: stoppingToken).ConfigureAwait(false);

                if (replayed > 0)
                {
                    _metrics?.TrackWalReplayed(replayed);
                    _logger.LogInformation("Replayed {Count} telemetry records from NDJSON WAL to TrackerService.", replayed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Suppressed WAL replay loop exception.");
            }
        }
    }

    private static async Task CoalesceBatchAsync(
        ChannelReader<TrackerTelemetryRecord> reader,
        List<TrackerTelemetryRecord> batch,
        int maxBatchSize,
        int flushIntervalMs,
        CancellationToken stoppingToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        delayCts.CancelAfter(flushIntervalMs);

        try
        {
            while (batch.Count < maxBatchSize)
            {
                if (!await reader.WaitToReadAsync(delayCts.Token).ConfigureAwait(false))
                    break;

                while (batch.Count < maxBatchSize && reader.TryRead(out var record))
                    batch.Add(record);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Coalesce window expired; flush accumulated batch immediately.
        }
    }

    private async Task DrainRemainingAsync(
        ETrackerPipelineSeverity severity,
        ChannelReader<TrackerTelemetryRecord> reader,
        int maxBatchSize)
    {
        using var drainCts = new CancellationTokenSource(TimeSpan.FromSeconds(TrackerPipelineConstants.ShutdownDrainTimeoutSeconds));
        var batch = new List<TrackerTelemetryRecord>(maxBatchSize);

        try
        {
            while (reader.TryRead(out var record))
            {
                batch.Add(record);
                if (batch.Count >= maxBatchSize)
                {
                    await FlushBatchWithFallbackAsync(severity, batch, drainCts.Token, walCancellationToken: CancellationToken.None)
                        .ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await FlushBatchWithFallbackAsync(severity, batch, drainCts.Token, walCancellationToken: CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
            if (batch.Count > 0 && _options.EnableWalFallback && _fallbackSink != null)
            {
                await _fallbackSink.WriteFallbackBatchAsync(severity, batch, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task FlushBatchWithFallbackAsync(
        ETrackerPipelineSeverity severity,
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken,
        CancellationToken? walCancellationToken = null)
    {
        if (batch.Count == 0)
            return;

        CancellationToken effectiveWalToken = walCancellationToken ?? cancellationToken;

        if (IsCircuitOpen())
        {
            await SpoolToWalIfEnabledAsync(severity, batch, effectiveWalToken).ConfigureAwait(false);
            return;
        }

        bool shipped = await TryShipPrimaryGrpcAsync(severity, batch, cancellationToken).ConfigureAwait(false);
        if (!shipped)
        {
            await SpoolToWalIfEnabledAsync(severity, batch, effectiveWalToken).ConfigureAwait(false);
        }
    }

    internal async Task<bool> TryShipPrimaryGrpcAsync(
        ETrackerPipelineSeverity severity,
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var shipper = scope.ServiceProvider.GetService<ITrackerLogBatchShipper>();
            if (shipper == null)
                return false;

            bool shipped = await shipper.ShipBatchAsync(batch, cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(TrackerPipelineConstants.PushRpcTimeoutSeconds), cancellationToken)
                .ConfigureAwait(false);
            if (!shipped)
            {
                RecordShipFailure(severity, batch.Count, exception: null);
                return false;
            }

            Interlocked.Exchange(ref _consecutiveFailures, 0);
            Volatile.Write(ref _circuitOpenUntilUtcTicks, 0);
            _metrics?.TrackFlushed(batch.Count);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            RecordShipFailure(severity, batch.Count, ex);
            return false;
        }
    }

    private void RecordShipFailure(
        ETrackerPipelineSeverity severity,
        int batchCount,
        Exception? exception)
    {
        _metrics?.TrackFlushError();
        int failures = Interlocked.Increment(ref _consecutiveFailures);
        int threshold = Math.Max(1, _options.CircuitBreakerFailureThreshold);
        if (failures >= threshold)
        {
            int openSeconds = Math.Max(5, _options.CircuitBreakerOpenSeconds);
            long openUntil = DateTime.UtcNow.AddSeconds(openSeconds).Ticks;
            Volatile.Write(ref _circuitOpenUntilUtcTicks, openUntil);
        }

        if (exception != null)
        {
            _logger.LogWarning(
                exception,
                "Failed to flush {Count} telemetry records for severity partition {Severity} to TrackerService (failures={Failures}).",
                batchCount,
                severity,
                failures);
        }
        else
        {
            _logger.LogWarning(
                "TrackerService batch shipper returned false for {Count} telemetry records in severity partition {Severity} (failures={Failures}).",
                batchCount,
                severity,
                failures);
        }
    }

    private async Task SpoolToWalIfEnabledAsync(
        ETrackerPipelineSeverity severity,
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken)
    {
        if (!_options.EnableWalFallback || _fallbackSink == null)
            return;

        bool spooled = await _fallbackSink.WriteFallbackBatchAsync(severity, batch, cancellationToken)
            .ConfigureAwait(false);
        if (spooled)
            _metrics?.TrackFallbackSpool(batch.Count);
    }

    private bool IsCircuitOpen()
    {
        long openUntilTicks = Volatile.Read(ref _circuitOpenUntilUtcTicks);
        return openUntilTicks > 0 && DateTime.UtcNow.Ticks < openUntilTicks;
    }
}
