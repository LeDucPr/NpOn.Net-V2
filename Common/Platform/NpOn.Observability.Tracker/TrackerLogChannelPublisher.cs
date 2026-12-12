using System.Threading.Channels;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Thread-safe, non-blocking 3-partition bounded channel publisher (Error, Warning, Normal).
/// Error and Warning partitions retain newest records via DropOldest; Normal sheds via DropWrite so bursts never starve errors.
/// </summary>
public sealed class TrackerLogChannelPublisher : ITrackerLogPublisher
{
    private readonly Channel<TrackerTelemetryRecord> _errorChannel;
    private readonly Channel<TrackerTelemetryRecord> _warningChannel;
    private readonly Channel<TrackerTelemetryRecord> _normalChannel;
    private readonly TrackerClientMetrics? _metrics;

    private long _errorDroppedCount;
    private long _warningDroppedCount;
    private long _normalDroppedCount;

    public TrackerLogChannelPublisher(
        int errorCapacity = TrackerPipelineConstants.ErrorChannelCapacity,
        int warningCapacity = TrackerPipelineConstants.WarningChannelCapacity,
        int normalCapacity = TrackerPipelineConstants.NormalChannelCapacity,
        TrackerClientMetrics? metrics = null)
    {
        _metrics = metrics;
        _errorChannel = CreateChannel(ETrackerPipelineSeverity.Error, errorCapacity, BoundedChannelFullMode.DropOldest);
        _warningChannel = CreateChannel(ETrackerPipelineSeverity.Warning, warningCapacity, BoundedChannelFullMode.DropOldest);
        _normalChannel = CreateChannel(ETrackerPipelineSeverity.Normal, normalCapacity, BoundedChannelFullMode.DropWrite);
    }

    public bool TryPublish(TrackerTelemetryRecord record)
    {
        if (record == null)
            return false;

        try
        {
            var writer = GetWriter(record.SeverityBucket);
            bool written = writer.TryWrite(record);
            if (written)
                _metrics?.TrackEnqueued();
            else
                _metrics?.TrackDropped();
            return written;
        }
        catch
        {
            return false;
        }
    }

    public long GetDroppedCount(ETrackerPipelineSeverity severity) => severity switch
    {
        ETrackerPipelineSeverity.Error => Interlocked.Read(ref _errorDroppedCount),
        ETrackerPipelineSeverity.Warning => Interlocked.Read(ref _warningDroppedCount),
        _ => Interlocked.Read(ref _normalDroppedCount)
    };

    public int GetQueueDepth(ETrackerPipelineSeverity severity) =>
        GetChannel(severity).Reader.Count;

    internal ChannelReader<TrackerTelemetryRecord> GetReader(ETrackerPipelineSeverity severity) =>
        GetChannel(severity).Reader;

    internal void CompleteAll()
    {
        _errorChannel.Writer.TryComplete();
        _warningChannel.Writer.TryComplete();
        _normalChannel.Writer.TryComplete();
    }

    private ChannelWriter<TrackerTelemetryRecord> GetWriter(ETrackerPipelineSeverity severity) =>
        GetChannel(severity).Writer;

    private Channel<TrackerTelemetryRecord> GetChannel(ETrackerPipelineSeverity severity) => severity switch
    {
        ETrackerPipelineSeverity.Error => _errorChannel,
        ETrackerPipelineSeverity.Warning => _warningChannel,
        _ => _normalChannel
    };

    private void IncrementDroppedCount(ETrackerPipelineSeverity severity)
    {
        switch (severity)
        {
            case ETrackerPipelineSeverity.Error:
                Interlocked.Increment(ref _errorDroppedCount);
                _metrics?.TrackDropped();
                break;
            case ETrackerPipelineSeverity.Warning:
                Interlocked.Increment(ref _warningDroppedCount);
                _metrics?.TrackDropped();
                break;
            default:
                Interlocked.Increment(ref _normalDroppedCount);
                break;
        }
    }

    private Channel<TrackerTelemetryRecord> CreateChannel(
        ETrackerPipelineSeverity severity,
        int capacity,
        BoundedChannelFullMode fullMode)
    {
        int safeCapacity = capacity > 0 ? capacity : TrackerPipelineConstants.NormalChannelCapacity;
        return Channel.CreateBounded<TrackerTelemetryRecord>(
            new BoundedChannelOptions(safeCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = fullMode,
                AllowSynchronousContinuations = false
            },
            _ => IncrementDroppedCount(severity));
    }
}
