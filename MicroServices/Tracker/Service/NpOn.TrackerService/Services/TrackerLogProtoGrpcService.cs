using Grpc.Core;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using ProtoTracker = NpOn.Protos.Tracker.V1;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public sealed class TrackerLogProtoGrpcService(ITrackerLogService trackerLogService)
    : ProtoTracker.TrackerLogProtoService.TrackerLogProtoServiceBase
{
    public override async Task<ProtoTracker.TrackerCommonResponseProto> PushLogs(
        ProtoTracker.TrackerLogsPushCommand request,
        ServerCallContext context)
    {
        var commands = request.Commands.Select(x => new TrackerLogAddCommand
        {
            EventDate = x.HasEventDateUnixMs
                ? DateTimeOffset.FromUnixTimeMilliseconds(x.EventDateUnixMs).UtcDateTime
                : null,
            Level = (ETrackerLogLevel)x.Level,
            Source = x.Source,
            Message = x.Message,
            TrackerLogTypes = x.TrackerLogTypes.Select(t => (ETrackerLogType)t).ToArray(),
            Attributes = new Dictionary<string, string>(x.Attributes),
            TraceId = string.IsNullOrWhiteSpace(x.TraceId) ? null : x.TraceId,
            CorrelationId = string.IsNullOrWhiteSpace(x.CorrelationId) ? null : x.CorrelationId,
            ServiceName = string.IsNullOrWhiteSpace(x.ServiceName) ? null : x.ServiceName,
            ActionName = string.IsNullOrWhiteSpace(x.ActionName) ? null : x.ActionName,
            Category = (ETrackerLogCategory)x.Category,
            SeverityBucket = (ETrackerSeverityBucket)x.SeverityBucket,
            IsSuccess = x.IsSuccess,
            HasWarning = x.HasWarning,
            StatusCode = x.StatusCode,
            DurationMs = x.DurationMs,
            QueryCode = string.IsNullOrWhiteSpace(x.QueryCode) ? null : x.QueryCode,
            ErrorCode = string.IsNullOrWhiteSpace(x.ErrorCode) ? null : x.ErrorCode,
            ErrorMessage = string.IsNullOrWhiteSpace(x.ErrorMessage) ? null : x.ErrorMessage,
            InputPayload = string.IsNullOrWhiteSpace(x.InputPayload) ? null : x.InputPayload,
            OutputSummary = string.IsNullOrWhiteSpace(x.OutputSummary) ? null : x.OutputSummary,
            ClientIp = string.IsNullOrWhiteSpace(x.ClientIp) ? null : x.ClientIp,
            AccountId = string.IsNullOrWhiteSpace(x.AccountId) ? null : x.AccountId,
            ProcessUid = string.IsNullOrWhiteSpace(x.ProcessUid) ? null : x.ProcessUid,
            ProcessUId = Guid.TryParse(x.ProcessUid, out var parsedProcessUid) && parsedProcessUid != Guid.Empty
                ? parsedProcessUid
                : null
        }).ToArray();

        var result = await trackerLogService.PushLogs(commands);
        var reply = new ProtoTracker.TrackerCommonResponseProto
        {
            Status = result.Status,
            Version = result.Version,
            ServerTimeUnixMs = new DateTimeOffset(DateTime.SpecifyKind(result.ServerTime, DateTimeKind.Utc)).ToUnixTimeMilliseconds()
        };
        if (result.ErrorCode.HasValue) reply.ErrorCode = (int)result.ErrorCode.Value;
        if (result.TotalRow.HasValue) reply.TotalRow = result.TotalRow.Value;
        if (result.ErrorMessages is { Count: > 0 }) reply.ErrorMessages.AddRange(result.ErrorMessages);
        return reply;
    }
}
