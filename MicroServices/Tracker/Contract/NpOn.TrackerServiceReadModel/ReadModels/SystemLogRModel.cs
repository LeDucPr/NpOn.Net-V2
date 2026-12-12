using Common.Extensions.NpOn.CommonMode;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using ProtoBuf;

namespace MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;

/// <summary>
/// Read model representing a persisted log record from ClickHouse <c>system_log</c>.
/// </summary>
[ProtoContract]
public sealed record SystemLogRModel : BaseTrackerRModelFromGrpcTable
{
    [ProtoMember(1)] public required Guid Id { get; set; }
    [ProtoMember(2)] public DateTime EventDate { get; set; }
    [ProtoMember(3)] public ETrackerLogLevel Level { get; set; }
    [ProtoMember(4)] public string? Source { get; set; }
    [ProtoMember(5)] public string? Message { get; set; }
    [ProtoMember(6)] public ETrackerLogType TrackerLogType { get; set; }
    public ETrackerLogType[] TrackerLogTypes => TrackerLogType.GetFlags();
    [ProtoMember(8)] public string? TraceId { get; set; }
    [ProtoMember(9)] public string? CorrelationId { get; set; }
    [ProtoMember(10)] public string? ServiceName { get; set; }
    [ProtoMember(11)] public string? ActionName { get; set; }
    [ProtoMember(12)] public ETrackerLogCategory Category { get; set; }
    [ProtoMember(13)] public ETrackerSeverityBucket SeverityBucket { get; set; }
    [ProtoMember(14)] public bool IsSuccess { get; set; }
    [ProtoMember(15)] public bool HasWarning { get; set; }
    [ProtoMember(16)] public int StatusCode { get; set; }
    [ProtoMember(17)] public double DurationMs { get; set; }
    [ProtoMember(18)] public string? QueryCode { get; set; }
    [ProtoMember(19)] public string? ErrorCode { get; set; }
    [ProtoMember(20)] public string? ErrorMessage { get; set; }
    [ProtoMember(21)] public string? InputPayload { get; set; }
    [ProtoMember(22)] public string? OutputSummary { get; set; }
    [ProtoMember(23)] public string? ClientIp { get; set; }
    [ProtoMember(24)] public string? AccountId { get; set; }
    [ProtoMember(25)] public string? SpanId { get; set; }
    [ProtoMember(26)] public string? ParentSpanId { get; set; }
    [ProtoMember(27)] public string? TargetService { get; set; }
    [ProtoMember(28)] public string? TargetEndpoint { get; set; }
    [ProtoMember(29)] public string? AttributesJson { get; set; }

    protected override void FieldMapper()
    {
        FieldMap ??= [];
        FieldMap.Add(nameof(Id), "id");
        FieldMap.Add(nameof(EventDate), "event_date");
        FieldMap.Add(nameof(Level), "level");
        FieldMap.Add(nameof(Source), "source");
        FieldMap.Add(nameof(Message), "message");
        FieldMap.Add(nameof(TrackerLogType), "log_type");
        FieldMap.Add(nameof(TraceId), "trace_id");
        FieldMap.Add(nameof(CorrelationId), "correlation_id");
        FieldMap.Add(nameof(ServiceName), "service_name");
        FieldMap.Add(nameof(ActionName), "action_name");
        FieldMap.Add(nameof(Category), "category");
        FieldMap.Add(nameof(SeverityBucket), "severity_bucket");
        FieldMap.Add(nameof(IsSuccess), "is_success");
        FieldMap.Add(nameof(HasWarning), "has_warning");
        FieldMap.Add(nameof(StatusCode), "status_code");
        FieldMap.Add(nameof(DurationMs), "duration_ms");
        FieldMap.Add(nameof(QueryCode), "query_code");
        FieldMap.Add(nameof(ErrorCode), "error_code");
        FieldMap.Add(nameof(ErrorMessage), "error_message");
        FieldMap.Add(nameof(InputPayload), "input_payload");
        FieldMap.Add(nameof(OutputSummary), "output_summary");
        FieldMap.Add(nameof(ClientIp), "client_ip");
        FieldMap.Add(nameof(AccountId), "account_id");
        FieldMap.Add(nameof(SpanId), "span_id");
        FieldMap.Add(nameof(ParentSpanId), "parent_span_id");
        FieldMap.Add(nameof(TargetService), "target_service");
        FieldMap.Add(nameof(TargetEndpoint), "target_endpoint");
        FieldMap.Add(nameof(AttributesJson), "attributes_json");
    }
}
