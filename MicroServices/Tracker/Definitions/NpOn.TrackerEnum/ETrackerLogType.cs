using System.ComponentModel.DataAnnotations;

namespace MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

[Flags]
public enum ETrackerLogType : byte
{
    [Display(Name = "ErrorLog")] ErrorLog = 1 << 0,
    [Display(Name = "EventLog")] EventLog = 1 << 1,
    [Display(Name = "AuditLog")] AuditLog = 1 << 2,
    [Display(Name = "TraceLog")] TraceLog = 1 << 3
}

[Flags]
public enum ETrackerLogLevel : byte
{
    [Display(Name = "Information")] Information = 1 << 0,
    [Display(Name = "Warning")] Warning = 1 << 1,
    [Display(Name = "Error")] Error = 1 << 2,
    [Display(Name = "Critical")] Critical = 1 << 3,
    [Display(Name = "Debug")] Debug = 1 << 4
}

public enum ETrackerSeverityBucket
{
    [Display(Name = "normal")] Normal = 1,
    [Display(Name = "warning")] Warning = 2,
    [Display(Name = "error")] Error = 3
}

public enum ETrackerLogCategory
{
    [Display(Name = "GatewayHttpRequest")] GatewayHttpRequest = 1,
    [Display(Name = "GrpcInbound")] GrpcInbound = 2,
    [Display(Name = "GrpcOutbound")] GrpcOutbound = 3,
    [Display(Name = "DbQuery")] DbQuery = 4,
    [Display(Name = "DbCommand")] DbCommand = 5,
    [Display(Name = "DomainEvent")] DomainEvent = 6,
    [Display(Name = "SecurityAudit")] SecurityAudit = 7,
    [Display(Name = "BackgroundJob")] BackgroundJob = 8
}

public enum ETrackerQueryCode
{
    [Display(Name = "tracker_system_log_search_by_severity")]
    SystemLogSearchBySeverity = 1,

    [Display(Name = "tracker_system_log_search_by_trace")]
    SystemLogSearchByTrace = 2,

    [Display(Name = "tracker_system_log_stats_by_minute")]
    SystemLogStatsByMinute = 3
}

public static class TrackerEnumExtensions
{
    public static ETrackerSeverityBucket ToSeverityBucket(this ETrackerLogLevel level)
    {
        if ((level & (ETrackerLogLevel.Error | ETrackerLogLevel.Critical)) != 0)
            return ETrackerSeverityBucket.Error;
        if ((level & ETrackerLogLevel.Warning) != 0)
            return ETrackerSeverityBucket.Warning;
        return ETrackerSeverityBucket.Normal;
    }

    public static string ToBucketLabel(this ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => "error",
        ETrackerSeverityBucket.Warning => "warning",
        _ => "normal"
    };

    public static string ToCategoryLabel(this ETrackerLogCategory category) => category switch
    {
        ETrackerLogCategory.GatewayHttpRequest => "GatewayHttpRequest",
        ETrackerLogCategory.GrpcInbound => "GrpcInbound",
        ETrackerLogCategory.GrpcOutbound => "GrpcOutbound",
        ETrackerLogCategory.DbQuery => "DbQuery",
        ETrackerLogCategory.DbCommand => "DbCommand",
        ETrackerLogCategory.DomainEvent => "DomainEvent",
        ETrackerLogCategory.SecurityAudit => "SecurityAudit",
        ETrackerLogCategory.BackgroundJob => "BackgroundJob",
        _ => "Unknown"
    };

    public static string ToQueryCode(this ETrackerQueryCode queryCode) => queryCode switch
    {
        ETrackerQueryCode.SystemLogSearchBySeverity => "tracker_system_log_search_by_severity",
        ETrackerQueryCode.SystemLogSearchByTrace => "tracker_system_log_search_by_trace",
        ETrackerQueryCode.SystemLogStatsByMinute => "tracker_system_log_stats_by_minute",
        _ => throw new ArgumentOutOfRangeException(nameof(queryCode), queryCode, "Unsupported tracker query code.")
    };
}
