using System.Diagnostics;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceDomain.Domains;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

/// <summary>
/// Runs 3 independent concurrent partition flush loops (Error, Warning, Normal)
/// so Normal log bursts cannot starve Error or Warning persistence.
/// </summary>
public sealed class TrackerLogBatchWriterService(
    ITrackerLogIngestionQueue queue,
    ITrackerLogBatchSink sink,
    ILogger<TrackerLogBatchWriterService> logger
) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tasks = new List<Task>(
            TrackerLogPartitionChannelOptions.ErrorWorkerCount +
            TrackerLogPartitionChannelOptions.WarningWorkerCount +
            TrackerLogPartitionChannelOptions.NormalWorkerCount);

        for (int i = 0; i < TrackerLogPartitionChannelOptions.ErrorWorkerCount; i++)
            tasks.Add(RunPartitionLoopAsync(ETrackerSeverityBucket.Error, stoppingToken));

        for (int i = 0; i < TrackerLogPartitionChannelOptions.WarningWorkerCount; i++)
            tasks.Add(RunPartitionLoopAsync(ETrackerSeverityBucket.Warning, stoppingToken));

        for (int i = 0; i < TrackerLogPartitionChannelOptions.NormalWorkerCount; i++)
            tasks.Add(RunPartitionLoopAsync(ETrackerSeverityBucket.Normal, stoppingToken));

        return Task.WhenAll(tasks);
    }

    private async Task RunPartitionLoopAsync(ETrackerSeverityBucket bucket, CancellationToken stoppingToken)
    {
        var reader = queue.GetReader(bucket);
        int maxBatchSize = TrackerLogPartitionChannelOptions.GetBatchSize(bucket);
        TimeSpan flushInterval = TrackerLogPartitionChannelOptions.GetFlushInterval(bucket);
        var batch = new List<SystemLog>(maxBatchSize);

        while (!stoppingToken.IsCancellationRequested || reader.Count > 0)
        {
            try
            {
                if (!await reader.WaitToReadAsync(stoppingToken))
                    break;

                using var flushCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                flushCts.CancelAfter(flushInterval);

                while (batch.Count < maxBatchSize)
                {
                    while (batch.Count < maxBatchSize && reader.TryRead(out var item))
                    {
                        batch.Add(item);
                    }

                    if (batch.Count >= maxBatchSize)
                        break;

                    try
                    {
                        if (!await reader.WaitToReadAsync(flushCts.Token))
                            break;
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                while (batch.Count < maxBatchSize && reader.TryRead(out var remaining))
                {
                    batch.Add(remaining);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error in TrackerLog partition loop for {Bucket}", bucket);
            }

            if (batch.Count > 0)
            {
                await FlushBatchAsync(bucket, batch, CancellationToken.None);
                batch.Clear();
            }

            if (stoppingToken.IsCancellationRequested && reader.Count == 0)
                break;
        }
    }

    private async Task FlushBatchAsync(
        ETrackerSeverityBucket bucket,
        List<SystemLog> batch,
        CancellationToken cancellationToken)
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        bool succeeded = false;
        try
        {
            succeeded = await sink.WriteBatchAsync(bucket, batch, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Batch sink threw unhandled exception for bucket {Bucket}", bucket);
        }
        finally
        {
            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            TrackerLogMetrics.SetQueueDepth(bucket, queue.GetDepth(bucket));
            TrackerLogMetrics.TrackBatchFlush(bucket, elapsedMs, batch.Count, succeeded);
        }
    }
}
