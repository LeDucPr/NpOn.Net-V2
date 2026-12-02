using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.StorageAdapter.NpOn.ITrackerStorageAdapter;

public interface ISystemLogStorageAdapter
{
    Task<List<SystemLogRModel>?> SearchBySeverityAsync(
        ETrackerSeverityBucket severityBucket,
        DateTime fromUtc,
        DateTime toUtc,
        string? serviceName = null,
        int limit = 100,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<List<SystemLogRModel>?> SearchByTraceAsync(
        string traceId,
        CancellationToken cancellationToken = default);

    Task<List<SystemLogMinuteStatsRModel>?> GetStatsByMinuteAsync(
        DateTime fromUtc,
        DateTime toUtc,
        ETrackerSeverityBucket? severityBucket = null,
        string? serviceName = null,
        CancellationToken cancellationToken = default);
}
