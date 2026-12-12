using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using ProtoBuf;

namespace MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;

/// <summary>
/// Read model representing aggregated per-minute log statistics from <c>mv_system_log_1m_stats</c>.
/// </summary>
[ProtoContract]
public sealed record SystemLogMinuteStatsRModel : BaseTrackerRModelFromGrpcTable
{
    [ProtoMember(1)] public DateTime BucketMinute { get; set; }
    [ProtoMember(2)] public ETrackerSeverityBucket SeverityBucket { get; set; }
    [ProtoMember(3)] public string? ServiceName { get; set; }
    [ProtoMember(4)] public ETrackerLogCategory Category { get; set; }
    [ProtoMember(5)] public long TotalCount { get; set; }
    [ProtoMember(6)] public long ErrorCount { get; set; }
    [ProtoMember(7)] public long WarningCount { get; set; }
    [ProtoMember(8)] public double TotalDurationMs { get; set; }

    protected override void FieldMapper()
    {
        FieldMap ??= [];
        FieldMap.Add(nameof(BucketMinute), "bucket_minute");
        FieldMap.Add(nameof(SeverityBucket), "severity_bucket");
        FieldMap.Add(nameof(ServiceName), "service_name");
        FieldMap.Add(nameof(Category), "category");
        FieldMap.Add(nameof(TotalCount), "total_count");
        FieldMap.Add(nameof(ErrorCount), "error_count");
        FieldMap.Add(nameof(WarningCount), "warning_count");
        FieldMap.Add(nameof(TotalDurationMs), "total_duration_ms");
    }
}
