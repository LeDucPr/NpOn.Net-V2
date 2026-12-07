using System.Threading.Channels;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceDomain.Domains;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public interface ITrackerLogIngestionQueue
{
    int EnqueueBatch(IEnumerable<TrackerLogAddCommand> commands);
    bool TryEnqueue(SystemLog log);
    ChannelReader<SystemLog> GetReader(ETrackerSeverityBucket bucket);
    int GetDepth(ETrackerSeverityBucket bucket);
}

/// <summary>
/// 3 physically isolated Bounded Channels (Error, Warning, Normal).
/// Normal sheds oldest entries under pressure; Error and Warning prioritize retention
/// and are never starved by Normal bursts.
/// </summary>
public sealed class TrackerLogPartitionedQueue : ITrackerLogIngestionQueue
{
    private readonly Channel<SystemLog> _errorChannel;
    private readonly Channel<SystemLog> _warningChannel;
    private readonly Channel<SystemLog> _normalChannel;

    public TrackerLogPartitionedQueue()
    {
        _errorChannel = Channel.CreateBounded<SystemLog>(new BoundedChannelOptions(TrackerLogPartitionChannelOptions.ErrorCap)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });

        _warningChannel = Channel.CreateBounded<SystemLog>(new BoundedChannelOptions(TrackerLogPartitionChannelOptions.WarningCap)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });

        _normalChannel = Channel.CreateBounded<SystemLog>(
            new BoundedChannelOptions(TrackerLogPartitionChannelOptions.NormalCap)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            },
            _ => TrackerLogMetrics.TrackDropped(ETrackerSeverityBucket.Normal, 1));
    }

    public int EnqueueBatch(IEnumerable<TrackerLogAddCommand> commands)
    {
        int enqueued = 0;
        foreach (var command in commands)
        {
            if (command == null) continue;
            var log = new SystemLog(command);
            if (TryEnqueue(log))
                enqueued++;
        }
        return enqueued;
    }

    public bool TryEnqueue(SystemLog log)
    {
        ETrackerSeverityBucket bucket = Enum.IsDefined(log.SeverityBucket) && log.SeverityBucket != 0
            ? log.SeverityBucket
            : log.Level.ToSeverityBucket();

        TrackerLogMetrics.TrackIngested(bucket, log.Category, 1);

        Channel<SystemLog> target = GetChannel(bucket);
        bool written = target.Writer.TryWrite(log);
        if (!written)
        {
            TrackerLogMetrics.TrackDropped(bucket, 1);
        }

        TrackerLogMetrics.SetQueueDepth(bucket, target.Reader.Count);
        return written;
    }

    public ChannelReader<SystemLog> GetReader(ETrackerSeverityBucket bucket) => GetChannel(bucket).Reader;

    public int GetDepth(ETrackerSeverityBucket bucket) => GetChannel(bucket).Reader.Count;

    private Channel<SystemLog> GetChannel(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => _errorChannel,
        ETrackerSeverityBucket.Warning => _warningChannel,
        _ => _normalChannel
    };
}
