using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.StorageAdapter.NpOn.ITrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.GeneralProtoClient;
using NpOn.Protos.General.V1;

namespace MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter;

public class SystemLogStorageAdapter(
    IClickHouseFactoryWrapper clickHouseFactoryWrapper,
    ITrackerGeneralCommandClient generalCommandClient
) : ISystemLogStorageAdapter
{
    private const int DefaultPageLimit = 100;
    private const int MaxPageLimit = 1_000;
    private const int UnfilteredSeverityBucketValue = 0;

    public SystemLogStorageAdapter(
        IClickHouseFactoryWrapper clickHouseFactoryWrapper,
        FldMasterProtoService.FldMasterProtoServiceClient fldMasterProtoClient,
        ITrackerGeneralCommandCache? l1Cache = null)
        : this(clickHouseFactoryWrapper, new TrackerGeneralProtoCommandClient(fldMasterProtoClient, l1Cache))
    {
    }

    public async Task<List<SystemLogRModel>?> SearchBySeverityAsync(
        ETrackerSeverityBucket severityBucket,
        DateTime fromUtc,
        DateTime toUtc,
        string? serviceName = null,
        int limit = DefaultPageLimit,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var command = await generalCommandClient.GetExecCommandAsync(
            ETrackerQueryCode.SystemLogSearchBySeverity,
            cancellationToken);
        if (command == null)
            return null;

        int safeLimit = limit <= 0 ? DefaultPageLimit : Math.Min(limit, MaxPageLimit);
        int safeOffset = offset < 0 ? 0 : offset;

        command
            .AddParameterValue("severity_bucket", (int)severityBucket)
            .AddParameterValue("from_utc", NormalizeUtc(fromUtc))
            .AddParameterValue("to_utc", NormalizeUtc(toUtc))
            .AddParameterValue("service_name", serviceName ?? string.Empty)
            .AddParameterValue("limit", safeLimit)
            .AddParameterValue("offset", safeOffset);

        var result = await clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogRModel>();
    }

    public async Task<List<SystemLogRModel>?> SearchByTraceAsync(
        string traceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(traceId))
            return [];

        var command = await generalCommandClient.GetExecCommandAsync(
            ETrackerQueryCode.SystemLogSearchByTrace,
            cancellationToken);
        if (command == null)
            return null;

        command.AddParameterValue("trace_id", traceId);

        var result = await clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogRModel>();
    }

    public async Task<List<SystemLogMinuteStatsRModel>?> GetStatsByMinuteAsync(
        DateTime fromUtc,
        DateTime toUtc,
        ETrackerSeverityBucket? severityBucket = null,
        string? serviceName = null,
        CancellationToken cancellationToken = default)
    {
        var command = await generalCommandClient.GetExecCommandAsync(
            ETrackerQueryCode.SystemLogStatsByMinute,
            cancellationToken);
        if (command == null)
            return null;

        command
            .AddParameterValue("from_utc", NormalizeUtc(fromUtc))
            .AddParameterValue("to_utc", NormalizeUtc(toUtc))
            .AddParameterValue(
                "severity_bucket",
                severityBucket.HasValue ? (int)severityBucket.Value : UnfilteredSeverityBucketValue)
            .AddParameterValue("service_name", serviceName ?? string.Empty);

        var result = await clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogMinuteStatsRModel>();
    }

    private static DateTime NormalizeUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
}
