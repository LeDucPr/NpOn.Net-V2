using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Lock-free per-service Prometheus metrics matching facare 1:1 plus latency histogram buckets, WAL fallback/replay, and Saga counters.
/// </summary>
public sealed class TrackerClientMetrics
{
    private static readonly double[] LatencyBucketsMs = [5, 10, 25, 50, 100, 250, 500, 1000, 2000, 5000, 10000];

    private readonly string _serviceName;
    private readonly bool _trackerEnabled;

    // [protocol(0=http,1=grpc) * 3 + severity(0=normal,1=warning,2=error)]
    private readonly long[] _requestsByProtocolAndSeverity = new long[6];
    private readonly long[] _durationSumMicrosByProtocol = new long[2];
    private readonly long[] _durationCountByProtocol = new long[2];
    private readonly long[] _histogramBucketsByProtocol = new long[2 * (LatencyBucketsMs.Length + 1)];

    // [0=warning, 1=error]
    private readonly long[] _appLogsBySeverity = new long[2];

    private long _enqueuedTotal;
    private long _droppedTotal;
    private long _flushedTotal;
    private long _flushErrorsTotal;
    private long _fallbackSpoolTotal;
    private long _walReplayedTotal;

    private readonly ConcurrentDictionary<string, long> _sagaEventsByStage = new(StringComparer.Ordinal);

    public TrackerClientMetrics(TrackerPipelineOptions options)
    {
        _serviceName = EscapeLabel(string.IsNullOrWhiteSpace(options.ServiceName)
            ? TrackerPipelineConstants.DefaultServiceName
            : options.ServiceName);
        _trackerEnabled = options.Enabled;
    }

    public void TrackRequest(bool isGrpc, ETrackerPipelineSeverity severity, double durationMs)
    {
        int protoIdx = isGrpc ? 1 : 0;
        int sevIdx = severity switch
        {
            ETrackerPipelineSeverity.Warning => 1,
            ETrackerPipelineSeverity.Error => 2,
            _ => 0
        };

        Interlocked.Increment(ref _requestsByProtocolAndSeverity[protoIdx * 3 + sevIdx]);
        Interlocked.Increment(ref _durationCountByProtocol[protoIdx]);
        long micros = durationMs > 0 ? (long)(durationMs * 1000.0) : 0;
        Interlocked.Add(ref _durationSumMicrosByProtocol[protoIdx], micros);

        int bucketBase = protoIdx * (LatencyBucketsMs.Length + 1);
        for (int i = 0; i < LatencyBucketsMs.Length; i++)
        {
            if (durationMs <= LatencyBucketsMs[i])
                Interlocked.Increment(ref _histogramBucketsByProtocol[bucketBase + i]);
        }
        Interlocked.Increment(ref _histogramBucketsByProtocol[bucketBase + LatencyBucketsMs.Length]);
    }

    public void TrackAppLog(ETrackerPipelineSeverity severity)
    {
        if (severity == ETrackerPipelineSeverity.Warning)
            Interlocked.Increment(ref _appLogsBySeverity[0]);
        else if (severity == ETrackerPipelineSeverity.Error)
            Interlocked.Increment(ref _appLogsBySeverity[1]);
    }

    public void TrackEnqueued(long count = 1)
    {
        if (count > 0) Interlocked.Add(ref _enqueuedTotal, count);
    }

    public void TrackDropped(long count = 1)
    {
        if (count > 0) Interlocked.Add(ref _droppedTotal, count);
    }

    public void TrackFlushed(long count)
    {
        if (count > 0) Interlocked.Add(ref _flushedTotal, count);
    }

    public void TrackFlushError() => Interlocked.Increment(ref _flushErrorsTotal);

    public void TrackFallbackSpool(long count)
    {
        if (count > 0) Interlocked.Add(ref _fallbackSpoolTotal, count);
    }

    public void TrackWalReplayed(long count)
    {
        if (count > 0) Interlocked.Add(ref _walReplayedTotal, count);
    }

    public void TrackSagaEvent(string stageName)
    {
        if (string.IsNullOrWhiteSpace(stageName))
            return;
        _sagaEventsByStage.AddOrUpdate(stageName, 1, static (_, existing) => existing + 1);
    }

    public string Collect()
    {
        var sb = new StringBuilder(3072);

        sb.AppendLine("# HELP npon_service_up Service health indicator (1 = up).");
        sb.AppendLine("# TYPE npon_service_up gauge");
        sb.AppendLine($"npon_service_up{{service=\"{_serviceName}\"}} 1");

        sb.AppendLine("# HELP npon_service_tracker_enabled Whether Tracker telemetry pipeline is enabled (1 = enabled).");
        sb.AppendLine("# TYPE npon_service_tracker_enabled gauge");
        sb.AppendLine($"npon_service_tracker_enabled{{service=\"{_serviceName}\"}} {(_trackerEnabled ? 1 : 0)}");

        sb.AppendLine("# HELP npon_service_requests_total Total HTTP/gRPC requests observed by protocol and severity.");
        sb.AppendLine("# TYPE npon_service_requests_total counter");
        AppendProtocolSeverity(sb, "http", 0);
        AppendProtocolSeverity(sb, "grpc", 1);

        sb.AppendLine("# HELP npon_service_request_duration_ms Request latency histogram in milliseconds.");
        sb.AppendLine("# TYPE npon_service_request_duration_ms histogram");
        AppendHistogram(sb, "http", 0);
        AppendHistogram(sb, "grpc", 1);

        sb.AppendLine("# HELP npon_service_app_logs_total Total warning/error application logs emitted.");
        sb.AppendLine("# TYPE npon_service_app_logs_total counter");
        sb.AppendLine($"npon_service_app_logs_total{{service=\"{_serviceName}\",severity_bucket=\"warning\"}} {Volatile.Read(ref _appLogsBySeverity[0])}");
        sb.AppendLine($"npon_service_app_logs_total{{service=\"{_serviceName}\",severity_bucket=\"error\"}} {Volatile.Read(ref _appLogsBySeverity[1])}");

        sb.AppendLine("# HELP npon_service_tracker_enqueued_total Total telemetry records enqueued into local channel.");
        sb.AppendLine("# TYPE npon_service_tracker_enqueued_total counter");
        sb.AppendLine($"npon_service_tracker_enqueued_total{{service=\"{_serviceName}\"}} {Volatile.Read(ref _enqueuedTotal)}");

        sb.AppendLine("# HELP npon_service_tracker_dropped_total Total telemetry records dropped by local channel.");
        sb.AppendLine("# TYPE npon_service_tracker_dropped_total counter");
        sb.AppendLine($"npon_service_tracker_dropped_total{{service=\"{_serviceName}\"}} {Volatile.Read(ref _droppedTotal)}");

        sb.AppendLine("# HELP npon_service_tracker_flushed_total Total telemetry records shipped to TrackerService.");
        sb.AppendLine("# TYPE npon_service_tracker_flushed_total counter");
        sb.AppendLine($"npon_service_tracker_flushed_total{{service=\"{_serviceName}\"}} {Volatile.Read(ref _flushedTotal)}");

        sb.AppendLine("# HELP npon_service_tracker_flush_errors_total Total TrackerService gRPC flush failures.");
        sb.AppendLine("# TYPE npon_service_tracker_flush_errors_total counter");
        sb.AppendLine($"npon_service_tracker_flush_errors_total{{service=\"{_serviceName}\"}} {Volatile.Read(ref _flushErrorsTotal)}");

        sb.AppendLine("# HELP npon_service_tracker_fallback_total Total telemetry records spooled to local NDJSON WAL fallback.");
        sb.AppendLine("# TYPE npon_service_tracker_fallback_total counter");
        sb.AppendLine($"npon_service_tracker_fallback_total{{service=\"{_serviceName}\",sink=\"ndjson_wal\"}} {Volatile.Read(ref _fallbackSpoolTotal)}");

        sb.AppendLine("# HELP npon_service_tracker_wal_replayed_total Total spooled WAL records replayed to TrackerService.");
        sb.AppendLine("# TYPE npon_service_tracker_wal_replayed_total counter");
        sb.AppendLine($"npon_service_tracker_wal_replayed_total{{service=\"{_serviceName}\"}} {Volatile.Read(ref _walReplayedTotal)}");

        if (!_sagaEventsByStage.IsEmpty)
        {
            sb.AppendLine("# HELP npon_service_saga_events_total Total Saga lifecycle events observed by stage.");
            sb.AppendLine("# TYPE npon_service_saga_events_total counter");
            foreach (var kvp in _sagaEventsByStage.OrderBy(static k => k.Key, StringComparer.Ordinal))
            {
                sb.AppendLine($"npon_service_saga_events_total{{service=\"{_serviceName}\",stage=\"{EscapeLabel(kvp.Key)}\"}} {kvp.Value}");
            }
        }

        return sb.ToString();
    }

    private void AppendProtocolSeverity(StringBuilder sb, string proto, int protoIdx)
    {
        sb.AppendLine($"npon_service_requests_total{{service=\"{_serviceName}\",protocol=\"{proto}\",severity_bucket=\"normal\"}} {Volatile.Read(ref _requestsByProtocolAndSeverity[protoIdx * 3])}");
        sb.AppendLine($"npon_service_requests_total{{service=\"{_serviceName}\",protocol=\"{proto}\",severity_bucket=\"warning\"}} {Volatile.Read(ref _requestsByProtocolAndSeverity[protoIdx * 3 + 1])}");
        sb.AppendLine($"npon_service_requests_total{{service=\"{_serviceName}\",protocol=\"{proto}\",severity_bucket=\"error\"}} {Volatile.Read(ref _requestsByProtocolAndSeverity[protoIdx * 3 + 2])}");
    }

    private void AppendHistogram(StringBuilder sb, string proto, int protoIdx)
    {
        int bucketBase = protoIdx * (LatencyBucketsMs.Length + 1);
        for (int i = 0; i < LatencyBucketsMs.Length; i++)
        {
            long val = Volatile.Read(ref _histogramBucketsByProtocol[bucketBase + i]);
            sb.AppendLine($"npon_service_request_duration_ms_bucket{{service=\"{_serviceName}\",protocol=\"{proto}\",le=\"{LatencyBucketsMs[i].ToString(CultureInfo.InvariantCulture)}\"}} {val}");
        }
        long infVal = Volatile.Read(ref _histogramBucketsByProtocol[bucketBase + LatencyBucketsMs.Length]);
        sb.AppendLine($"npon_service_request_duration_ms_bucket{{service=\"{_serviceName}\",protocol=\"{proto}\",le=\"+Inf\"}} {infVal}");

        double sumMs = Volatile.Read(ref _durationSumMicrosByProtocol[protoIdx]) / 1000.0;
        long count = Volatile.Read(ref _durationCountByProtocol[protoIdx]);
        sb.AppendLine($"npon_service_request_duration_ms_sum{{service=\"{_serviceName}\",protocol=\"{proto}\"}} {sumMs.ToString("F3", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"npon_service_request_duration_ms_count{{service=\"{_serviceName}\",protocol=\"{proto}\"}} {count}");
    }

    private static string EscapeLabel(string raw) =>
        raw.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
