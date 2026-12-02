using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NpOn.Protos.Tracker.V1;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Background service that concurrently drains Error, Warning, and Normal channels in batches
/// and ships them to TrackerService via TrackerLogProtoServiceClient with full exception isolation.
/// </summary>
public sealed class TrackerLogBackgroundFlusher : BackgroundService
{
    private readonly TrackerLogChannelPublisher _publisher;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrackerLogBackgroundFlusher> _logger;
    private readonly TrackerPipelineOptions _options;

    public TrackerLogBackgroundFlusher(
        TrackerLogChannelPublisher publisher,
        IServiceScopeFactory scopeFactory,
        ILogger<TrackerLogBackgroundFlusher> logger,
        TrackerPipelineOptions? options = null)
    {
        _publisher = publisher;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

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

        await Task.WhenAll(errorLoop, warningLoop, normalLoop).ConfigureAwait(false);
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
                {
                    break;
                }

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
                    await FlushBatchAsync(severity, batch, stoppingToken).ConfigureAwait(false);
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
                {
                    break;
                }

                while (batch.Count < maxBatchSize && reader.TryRead(out var record))
                {
                    batch.Add(record);
                }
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
                    await FlushBatchAsync(severity, batch, drainCts.Token).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await FlushBatchAsync(severity, batch, drainCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Best-effort drain on shutdown; never throw during host stop.
        }
    }

    private async Task FlushBatchAsync(
        ETrackerPipelineSeverity severity,
        List<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            var pushCommand = new TrackerLogsPushCommand();
            for (int i = 0; i < batch.Count; i++)
            {
                pushCommand.Commands.Add(batch[i].ToProtoCommand());
            }

            using var scope = _scopeFactory.CreateScope();
            var client = scope.ServiceProvider.GetService<TrackerLogProtoService.TrackerLogProtoServiceClient>();
            if (client == null)
            {
                return;
            }

            var deadline = DateTime.UtcNow.AddSeconds(TrackerPipelineConstants.PushRpcTimeoutSeconds);
            await client.PushLogsAsync(pushCommand, deadline: deadline, cancellationToken: cancellationToken)
                .ResponseAsync
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown cancellation.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to flush {Count} telemetry records for severity partition {Severity} to TrackerService.",
                batch.Count,
                severity);
        }
    }
}
