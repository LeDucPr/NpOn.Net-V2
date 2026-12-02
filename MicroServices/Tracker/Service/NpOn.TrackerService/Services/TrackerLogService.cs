using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Service.NpOn.ITrackerService;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public class TrackerLogService(
    ITrackerLogIngestionQueue ingestionQueue,
    ILogger<CommonService> logger
) : CommonService(logger), ITrackerLogService
{
    public async Task<CommonResponse> PushLogs(TrackerLogAddCommand[]? commands)
    {
        return await CommonProcess((response) =>
        {
            TrackerLogMetrics.TrackPushLogsRequest(commands?.Length ?? 0);
            if (commands is not { Length: > 0 })
            {
                response.SetSuccess();
                return Task.CompletedTask;
            }

            int enqueuedCount = ingestionQueue.EnqueueBatch(commands);
            response.TotalRow = enqueuedCount;
            response.SetSuccess();
            return Task.CompletedTask;
        });
    }
}
