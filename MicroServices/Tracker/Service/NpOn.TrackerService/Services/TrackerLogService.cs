using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Service.NpOn.ITrackerService;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public class TrackerLogService : CommonService, ITrackerLogService
{
    private readonly ITrackerLogIngestionQueue _ingestionQueue;

    public TrackerLogService(
        ITrackerLogIngestionQueue ingestionQueue,
        ILogger<TrackerLogService> logger) : base(logger)
    {
        _ingestionQueue = ingestionQueue;
    }

    internal TrackerLogService(
        ITrackerLogIngestionQueue ingestionQueue,
        ILogger logger) : base(logger)
    {
        _ingestionQueue = ingestionQueue;
    }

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

            int enqueuedCount = _ingestionQueue.EnqueueBatch(commands);
            response.TotalRow = enqueuedCount;
            response.SetSuccess();
            return Task.CompletedTask;
        });
    }
}
