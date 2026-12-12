using System.Text.Json;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.Contract.NpOn.TrackerServiceDomain.Domains;

[TableLoader("system_log")]
public record SystemLog : BaseTrackerDomain
{
    [Field("id")] [Pk("id")] public Guid Id { get; set; }
    [Field("created_at")] public DateTime CreatedAt { get; set; }
    [Field("level")] public ETrackerLogLevel Level { get; set; }
    public ETrackerLogType[] TrackerLogTypes { get; set; } = null!;

    [Field("log_type")] public ETrackerLogType TrackerLogType => TrackerLogTypes.CombineFlags();
    [Field("source")] public string? Source { get; set; }
    [Field("message")] public string? Message { get; set; }
    [Field("process_uid")] public Guid? ProcessUId { get; set; }
    [Field("trace_id")] public string? TraceId { get; set; }
    [Field("correlation_id")] public string? CorrelationId { get; set; }
    [Field("service_name")] public string? ServiceName { get; set; }
    [Field("action_name")] public string? ActionName { get; set; }
    [Field("category")] public ETrackerLogCategory Category { get; set; }
    [Field("severity_bucket")] public ETrackerSeverityBucket SeverityBucket { get; set; }
    [Field("is_success")] public bool IsSuccess { get; set; }
    [Field("has_warning")] public bool HasWarning { get; set; }
    [Field("status_code")] public int StatusCode { get; set; }
    [Field("duration_ms")] public double DurationMs { get; set; }
    [Field("query_code")] public string? QueryCode { get; set; }
    [Field("error_code")] public string? ErrorCode { get; set; }
    [Field("error_message")] public string? ErrorMessage { get; set; }
    [Field("input_payload")] public string? InputPayload { get; set; }
    [Field("output_summary")] public string? OutputSummary { get; set; }
    [Field("client_ip")] public string? ClientIp { get; set; }
    [Field("account_id")] public string? AccountId { get; set; }
    [Field("span_id")] public string? SpanId { get; set; }
    [Field("parent_span_id")] public string? ParentSpanId { get; set; }
    [Field("target_service")] public string? TargetService { get; set; }
    [Field("target_endpoint")] public string? TargetEndpoint { get; set; }
    [Field("attributes_json")] public string? AttributesJson { get; set; }

    public SystemLog()
    {
        Id = IndexerMode.CreateGuid();
        CreatedAt = DateTime.UtcNow;
        TrackerLogTypes = [];
        SeverityBucket = ETrackerSeverityBucket.Normal;
    }

    public SystemLog(SystemLogRModel rModel)
    {
        Id = rModel.Id == Guid.Empty ? IndexerMode.CreateGuid() : rModel.Id;
        CreatedAt = rModel.CreatedAt ?? DateTime.UtcNow;
        Level = rModel.Level;
        TrackerLogTypes = rModel.TrackerLogTypes;
        Source = rModel.Source;
        Message = rModel.Message;
        ProcessUId = rModel.ProcessUId;
        TraceId = rModel.TraceId;
        CorrelationId = rModel.CorrelationId;
        ServiceName = rModel.ServiceName;
        ActionName = rModel.ActionName;
        Category = rModel.Category;
        SeverityBucket = Enum.IsDefined(rModel.SeverityBucket) && rModel.SeverityBucket != 0
            ? rModel.SeverityBucket
            : rModel.Level.ToSeverityBucket();
        IsSuccess = rModel.IsSuccess;
        HasWarning = rModel.HasWarning;
        StatusCode = rModel.StatusCode;
        DurationMs = rModel.DurationMs;
        QueryCode = rModel.QueryCode;
        ErrorCode = rModel.ErrorCode;
        ErrorMessage = rModel.ErrorMessage;
        InputPayload = rModel.InputPayload;
        OutputSummary = rModel.OutputSummary;
        ClientIp = rModel.ClientIp;
        AccountId = rModel.AccountId;
        SpanId = rModel.SpanId;
        ParentSpanId = rModel.ParentSpanId;
        TargetService = rModel.TargetService;
        TargetEndpoint = rModel.TargetEndpoint;
        AttributesJson = rModel.AttributesJson;
    }

    public SystemLog(TrackerLogAddCommand command)
    {
        Id = IndexerMode.CreateGuid();
        CreatedAt = command.EventDate ?? DateTime.UtcNow;
        Level = command.Level;
        TrackerLogTypes = command.TrackerLogTypes ?? [];
        Source = command.Source;
        Message = command.Message;
        ProcessUId = command.ProcessUId
            ?? (Guid.TryParse(command.ProcessUid, out var parsedProcessUid) && parsedProcessUid != Guid.Empty
                ? parsedProcessUid
                : null);
        TraceId = command.TraceId;
        CorrelationId = command.CorrelationId;
        ServiceName = command.ServiceName;
        ActionName = command.ActionName;
        Category = command.Category;
        SeverityBucket = Enum.IsDefined(command.SeverityBucket) && command.SeverityBucket != 0
            ? command.SeverityBucket
            : command.Level.ToSeverityBucket();
        IsSuccess = command.IsSuccess;
        HasWarning = command.HasWarning || SeverityBucket == ETrackerSeverityBucket.Warning;
        StatusCode = command.StatusCode;
        DurationMs = command.DurationMs;
        QueryCode = command.QueryCode;
        ErrorCode = command.ErrorCode;
        ErrorMessage = command.ErrorMessage;
        InputPayload = command.InputPayload;
        OutputSummary = command.OutputSummary;
        ClientIp = command.ClientIp;
        AccountId = command.AccountId;
        SpanId = command.SpanId;
        ParentSpanId = command.ParentSpanId;
        TargetService = command.TargetService;
        TargetEndpoint = command.TargetEndpoint;
        AttributesJson = !string.IsNullOrWhiteSpace(command.AttributesJson)
            ? command.AttributesJson
            : SerializeAttributes(command.Attributes);
    }

    private static string SerializeAttributes(Dictionary<string, string>? attributes)
    {
        if (attributes is not { Count: > 0 })
            return string.Empty;

        return JsonSerializer.Serialize(attributes);
    }
}
