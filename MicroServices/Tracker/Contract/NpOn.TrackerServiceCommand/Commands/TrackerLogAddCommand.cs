using System.Runtime.Serialization;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using ProtoBuf;

namespace MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;

/// <summary>
/// Command payload representing a structured telemetry/audit log entry pushed to TrackerService.
/// </summary>
[ProtoContract]
[DataContract]
public sealed record TrackerLogAddCommand : BaseTrackerCommand
{
    [ProtoMember(1)]
    [DataMember(Order = 1)]
    public DateTime? EventDate { get; set; }

    [ProtoMember(2)]
    [DataMember(Order = 2)]
    public required ETrackerLogLevel Level { get; set; }

    [ProtoMember(3)]
    [DataMember(Order = 3)]
    public required string Source { get; set; }

    [ProtoMember(4)]
    [DataMember(Order = 4)]
    public required string Message { get; set; }

    [ProtoMember(5)]
    [DataMember(Order = 5)]
    public required ETrackerLogType[] TrackerLogTypes { get; set; }

    [ProtoMember(6)]
    [DataMember(Order = 6)]
    public Dictionary<string, string> Attributes { get; set; } = new();

    [ProtoMember(7)]
    [DataMember(Order = 7)]
    public string? TraceId { get; set; }

    [ProtoMember(8)]
    [DataMember(Order = 8)]
    public string? CorrelationId { get; set; }

    [ProtoMember(9)]
    [DataMember(Order = 9)]
    public string? ServiceName { get; set; }

    [ProtoMember(10)]
    [DataMember(Order = 10)]
    public string? ActionName { get; set; }

    [ProtoMember(11)]
    [DataMember(Order = 11)]
    public ETrackerLogCategory Category { get; set; }

    [ProtoMember(12)]
    [DataMember(Order = 12)]
    public ETrackerSeverityBucket SeverityBucket { get; set; }

    [ProtoMember(13)]
    [DataMember(Order = 13)]
    public bool IsSuccess { get; set; }

    [ProtoMember(14)]
    [DataMember(Order = 14)]
    public bool HasWarning { get; set; }

    [ProtoMember(15)]
    [DataMember(Order = 15)]
    public int StatusCode { get; set; }

    [ProtoMember(16)]
    [DataMember(Order = 16)]
    public double DurationMs { get; set; }

    [ProtoMember(17)]
    [DataMember(Order = 17)]
    public string? QueryCode { get; set; }

    [ProtoMember(18)]
    [DataMember(Order = 18)]
    public new string? ErrorCode { get; set; }

    [ProtoMember(19)]
    [DataMember(Order = 19)]
    public string? ErrorMessage { get; set; }

    [ProtoMember(20)]
    [DataMember(Order = 20)]
    public string? InputPayload { get; set; }

    [ProtoMember(21)]
    [DataMember(Order = 21)]
    public string? OutputSummary { get; set; }

    [ProtoMember(22)]
    [DataMember(Order = 22)]
    public string? ClientIp { get; set; }

    [ProtoMember(23)]
    [DataMember(Order = 23)]
    public string? AccountId { get; set; }

    [ProtoMember(24)]
    [DataMember(Order = 24)]
    public string? ProcessUid { get; set; }

    [ProtoMember(25)]
    [DataMember(Order = 25)]
    public string? SpanId { get; set; }

    [ProtoMember(26)]
    [DataMember(Order = 26)]
    public string? ParentSpanId { get; set; }

    [ProtoMember(27)]
    [DataMember(Order = 27)]
    public string? TargetService { get; set; }

    [ProtoMember(28)]
    [DataMember(Order = 28)]
    public string? TargetEndpoint { get; set; }

    [ProtoMember(29)]
    [DataMember(Order = 29)]
    public string? AttributesJson { get; set; }
}
