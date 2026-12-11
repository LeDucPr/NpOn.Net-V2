using System.Globalization;
using System.Text;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public static class TrackerLogMetrics
{
    private const int BucketCount = 3;
    private const int CategorySlotCount = 9; // 0 (Unknown) + 1..8 (ETrackerLogCategory)

    private static readonly ETrackerSeverityBucket[] OrderedBuckets =
    [
        ETrackerSeverityBucket.Normal,
        ETrackerSeverityBucket.Warning,
        ETrackerSeverityBucket.Error
    ];

    private static readonly ETrackerLogCategory[] KnownCategories =
    [
        ETrackerLogCategory.GatewayHttpRequest,
        ETrackerLogCategory.GrpcInbound,
        ETrackerLogCategory.GrpcOutbound,
        ETrackerLogCategory.DbQuery,
        ETrackerLogCategory.DbCommand,
        ETrackerLogCategory.DomainEvent,
        ETrackerLogCategory.SecurityAudit,
        ETrackerLogCategory.BackgroundJob
    ];

    private static readonly long[] IngestedByBucketAndCategory = new long[BucketCount * CategorySlotCount];
    private static readonly long[] PersistedByBucket = new long[BucketCount];
    private static readonly long[] DroppedByBucket = new long[BucketCount];
    private static readonly long[] QueueDepthByBucket = new long[BucketCount];
    private static readonly long[] FlushDurationBitsByBucket = new long[BucketCount];
    private static readonly long[] FlushCountByBucket = new long[BucketCount];

    private static long _pushLogsRequests;
    private static long _pushLogsEmpty;
    private static int _clickHouseEnabled = 1;

    public static void SetClickHouseEnabled(bool enabled) =>
        Volatile.Write(ref _clickHouseEnabled, enabled ? 1 : 0);

    private static int ToBucketIndex(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Warning => 1,
        ETrackerSeverityBucket.Error => 2,
        _ => 0
    };

    private static int ToCategoryIndex(ETrackerLogCategory category)
    {
        int raw = (int)category;
        return raw is >= 1 and < CategorySlotCount ? raw : 0;
    }

    public static void TrackPushLogsRequest(int commandCount)
    {
        Interlocked.Increment(ref _pushLogsRequests);
        if (commandCount <= 0)
        {
            Interlocked.Increment(ref _pushLogsEmpty);
        }
    }

    public static void TrackIngested(ETrackerSeverityBucket bucket, ETrackerLogCategory category, long count = 1)
    {
        if (count <= 0) return;
        int idx = ToBucketIndex(bucket) * CategorySlotCount + ToCategoryIndex(category);
        Interlocked.Add(ref IngestedByBucketAndCategory[idx], count);
    }

    public static void TrackPersisted(ETrackerSeverityBucket bucket, long count)
    {
        if (count <= 0) return;
        Interlocked.Add(ref PersistedByBucket[ToBucketIndex(bucket)], count);
    }

    public static void TrackDropped(ETrackerSeverityBucket bucket, long count = 1)
    {
        if (count <= 0) return;
        Interlocked.Add(ref DroppedByBucket[ToBucketIndex(bucket)], count);
    }

    public static void SetQueueDepth(ETrackerSeverityBucket bucket, int depth)
    {
        Volatile.Write(ref QueueDepthByBucket[ToBucketIndex(bucket)], depth < 0 ? 0 : depth);
    }

    public static void TrackBatchFlush(ETrackerSeverityBucket bucket, double durationMs, int batchSize, bool succeeded)
    {
        int idx = ToBucketIndex(bucket);
        Interlocked.Increment(ref FlushCountByBucket[idx]);
        Volatile.Write(ref FlushDurationBitsByBucket[idx], BitConverter.DoubleToInt64Bits(durationMs));

        if (succeeded)
            TrackPersisted(bucket, batchSize);
        else
            TrackDropped(bucket, batchSize);
    }

    public static string Collect(ITrackerLogIngestionQueue? queue = null)
    {
        var builder = new StringBuilder(2048);

        builder.AppendLine("# HELP npon_tracker_clickhouse_enabled Whether ClickHouse sink is enabled and healthy (1 = enabled, 0 = disabled).");
        builder.AppendLine("# TYPE npon_tracker_clickhouse_enabled gauge");
        builder.AppendLine($"npon_tracker_clickhouse_enabled {Volatile.Read(ref _clickHouseEnabled)}");

        builder.AppendLine("# HELP npon_tracker_push_logs_requests_total Total push log requests received by TrackerLogService.");
        builder.AppendLine("# TYPE npon_tracker_push_logs_requests_total counter");
        builder.AppendLine($"npon_tracker_push_logs_requests_total {Volatile.Read(ref _pushLogsRequests)}");

        builder.AppendLine("# HELP npon_tracker_push_logs_empty_total Push log requests with no commands.");
        builder.AppendLine("# TYPE npon_tracker_push_logs_empty_total counter");
        builder.AppendLine($"npon_tracker_push_logs_empty_total {Volatile.Read(ref _pushLogsEmpty)}");

        builder.AppendLine("# HELP npon_tracker_logs_ingested_total Total log entries ingested into Tracker partitions.");
        builder.AppendLine("# TYPE npon_tracker_logs_ingested_total counter");
        foreach (var bucket in OrderedBuckets)
        {
            int bIdx = ToBucketIndex(bucket);
            string bLabel = bucket.ToBucketLabel();

            long unknownCount = Volatile.Read(ref IngestedByBucketAndCategory[bIdx * CategorySlotCount]);
            if (unknownCount > 0)
            {
                builder.AppendLine($"npon_tracker_logs_ingested_total{{severity_bucket=\"{bLabel}\",category=\"Unknown\"}} {unknownCount}");
            }

            foreach (var category in KnownCategories)
            {
                int cIdx = ToCategoryIndex(category);
                long count = Volatile.Read(ref IngestedByBucketAndCategory[bIdx * CategorySlotCount + cIdx]);
                builder.AppendLine($"npon_tracker_logs_ingested_total{{severity_bucket=\"{bLabel}\",category=\"{category.ToCategoryLabel()}\"}} {count}");
            }
        }

        builder.AppendLine("# HELP npon_tracker_logs_persisted_total Total log entries persisted by partition.");
        builder.AppendLine("# TYPE npon_tracker_logs_persisted_total counter");
        foreach (var bucket in OrderedBuckets)
        {
            long val = Volatile.Read(ref PersistedByBucket[ToBucketIndex(bucket)]);
            builder.AppendLine($"npon_tracker_logs_persisted_total{{severity_bucket=\"{bucket.ToBucketLabel()}\"}} {val}");
        }

        builder.AppendLine("# HELP npon_tracker_logs_dropped_total Total log entries dropped by partition.");
        builder.AppendLine("# TYPE npon_tracker_logs_dropped_total counter");
        foreach (var bucket in OrderedBuckets)
        {
            long val = Volatile.Read(ref DroppedByBucket[ToBucketIndex(bucket)]);
            builder.AppendLine($"npon_tracker_logs_dropped_total{{severity_bucket=\"{bucket.ToBucketLabel()}\"}} {val}");
        }

        builder.AppendLine("# HELP npon_tracker_queue_depth Current queue depth per severity partition.");
        builder.AppendLine("# TYPE npon_tracker_queue_depth gauge");
        foreach (var bucket in OrderedBuckets)
        {
            long depth = queue != null
                ? queue.GetDepth(bucket)
                : Volatile.Read(ref QueueDepthByBucket[ToBucketIndex(bucket)]);
            builder.AppendLine($"npon_tracker_queue_depth{{severity_bucket=\"{bucket.ToBucketLabel()}\"}} {depth}");
        }

        builder.AppendLine("# HELP npon_tracker_batch_flush_duration_ms Last batch flush duration in milliseconds per severity partition.");
        builder.AppendLine("# TYPE npon_tracker_batch_flush_duration_ms gauge");
        foreach (var bucket in OrderedBuckets)
        {
            long bits = Volatile.Read(ref FlushDurationBitsByBucket[ToBucketIndex(bucket)]);
            double durationMs = BitConverter.Int64BitsToDouble(bits);
            builder.AppendLine(
                $"npon_tracker_batch_flush_duration_ms{{severity_bucket=\"{bucket.ToBucketLabel()}\"}} {durationMs.ToString("F3", CultureInfo.InvariantCulture)}");
        }

        builder.AppendLine("# HELP npon_tracker_batch_flush_count_total Total batch flush operations executed per severity partition.");
        builder.AppendLine("# TYPE npon_tracker_batch_flush_count_total counter");
        foreach (var bucket in OrderedBuckets)
        {
            long count = Volatile.Read(ref FlushCountByBucket[ToBucketIndex(bucket)]);
            builder.AppendLine($"npon_tracker_batch_flush_count_total{{severity_bucket=\"{bucket.ToBucketLabel()}\"}} {count}");
        }

        return builder.ToString();
    }

    public static object CollectJson(ITrackerLogIngestionQueue? queue = null)
    {
        long totalIngested = 0;
        for (int i = 0; i < IngestedByBucketAndCategory.Length; i++)
            totalIngested += Volatile.Read(ref IngestedByBucketAndCategory[i]);

        long totalPersisted = Volatile.Read(ref PersistedByBucket[0])
                              + Volatile.Read(ref PersistedByBucket[1])
                              + Volatile.Read(ref PersistedByBucket[2]);

        long totalDropped = Volatile.Read(ref DroppedByBucket[0])
                            + Volatile.Read(ref DroppedByBucket[1])
                            + Volatile.Read(ref DroppedByBucket[2]);

        return new
        {
            service = "TrackerService",
            clickHouseEnabled = Volatile.Read(ref _clickHouseEnabled) == 1,
            pushRequests = Volatile.Read(ref _pushLogsRequests),
            enqueued = totalIngested,
            written = totalPersisted,
            dropped = totalDropped,
            queueDepth = new
            {
                normal = queue?.GetDepth(ETrackerSeverityBucket.Normal) ?? Volatile.Read(ref QueueDepthByBucket[0]),
                warning = queue?.GetDepth(ETrackerSeverityBucket.Warning) ?? Volatile.Read(ref QueueDepthByBucket[1]),
                error = queue?.GetDepth(ETrackerSeverityBucket.Error) ?? Volatile.Read(ref QueueDepthByBucket[2])
            },
            lastFlushDurationMs = new
            {
                normal = BitConverter.Int64BitsToDouble(Volatile.Read(ref FlushDurationBitsByBucket[0])),
                warning = BitConverter.Int64BitsToDouble(Volatile.Read(ref FlushDurationBitsByBucket[1])),
                error = BitConverter.Int64BitsToDouble(Volatile.Read(ref FlushDurationBitsByBucket[2]))
            }
        };
    }
}
