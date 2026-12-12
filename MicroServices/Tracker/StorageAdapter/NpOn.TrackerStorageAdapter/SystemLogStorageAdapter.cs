using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.StorageAdapter.NpOn.ITrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.QueryProtoClient;
using Microsoft.Extensions.DependencyInjection;

namespace MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter;

public class SystemLogStorageAdapter : ISystemLogStorageAdapter
{
    private const int DefaultPageLimit = 100;
    private const int MaxPageLimit = 1_000;
    private const int UnfilteredSeverityBucketValue = 0;

    private readonly IClickHouseFactoryWrapper _clickHouseFactoryWrapper;
    private readonly ITrackerQueryCommandClient _queryCommandClient;

    [ActivatorUtilitiesConstructor]
    public SystemLogStorageAdapter(
        IClickHouseFactoryWrapper clickHouseFactoryWrapper,
        ITrackerQueryCommandClient queryCommandClient)
    {
        _clickHouseFactoryWrapper = clickHouseFactoryWrapper;
        _queryCommandClient = queryCommandClient;
    }

    public SystemLogStorageAdapter(
        IClickHouseFactoryWrapper clickHouseFactoryWrapper,
        IFldMasterService fldMasterService,
        ITrackerQueryCommandCache? l1Cache = null)
        : this(clickHouseFactoryWrapper, new TrackerQueryProtoCommandClient(fldMasterService, l1Cache))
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
        var command = await GetRequiredCommandAsync(
            ETrackerQueryCode.SystemLogSearchBySeverity,
            cancellationToken);

        int safeLimit = limit <= 0 ? DefaultPageLimit : Math.Min(limit, MaxPageLimit);
        int safeOffset = offset < 0 ? 0 : offset;

        command
            .AddParameterValue("severity_bucket", (int)severityBucket)
            .AddParameterValue("from_utc", NormalizeUtc(fromUtc))
            .AddParameterValue("to_utc", NormalizeUtc(toUtc))
            .AddParameterValue("service_name", serviceName ?? string.Empty)
            .AddParameterValue("limit", safeLimit)
            .AddParameterValue("offset", safeOffset);

        var result = await _clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogRModel>();
    }

    public async Task<List<SystemLogRModel>?> SearchByTraceAsync(
        string traceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(traceId))
            return [];

        var command = await GetRequiredCommandAsync(
            ETrackerQueryCode.SystemLogSearchByTrace,
            cancellationToken);

        command.AddParameterValue("trace_id", traceId);

        var result = await _clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogRModel>();
    }

    public async Task<List<SystemLogMinuteStatsRModel>?> GetStatsByMinuteAsync(
        DateTime fromUtc,
        DateTime toUtc,
        ETrackerSeverityBucket? severityBucket = null,
        string? serviceName = null,
        CancellationToken cancellationToken = default)
    {
        var command = await GetRequiredCommandAsync(
            ETrackerQueryCode.SystemLogStatsByMinute,
            cancellationToken);

        command
            .AddParameterValue("from_utc", NormalizeUtc(fromUtc))
            .AddParameterValue("to_utc", NormalizeUtc(toUtc))
            .AddParameterValue(
                "severity_bucket",
                severityBucket.HasValue ? (int)severityBucket.Value : UnfilteredSeverityBucketValue)
            .AddParameterValue("service_name", serviceName ?? string.Empty);

        var result = await _clickHouseFactoryWrapper.Execute(command);
        return result.ToList<SystemLogMinuteStatsRModel>();
    }

    private async Task<NpOnDbExecuteCommand> GetRequiredCommandAsync(
        ETrackerQueryCode queryCode,
        CancellationToken cancellationToken)
    {
        CommonResponse<NpOnDbExecuteCommand?> lookup =
            await _queryCommandClient.GetExecCommandResultAsync(queryCode, EDb.ClickHouse, cancellationToken);

        if (!lookup.Status || lookup.Data == null)
        {
            throw new InvalidOperationException(
                lookup.Message
                ?? $"Failed to resolve ClickHouse query '{queryCode.ToQueryCode()}' for '{EDb.ClickHouse}' from QueryService.");
        }

        return lookup.Data;
    }

    private static DateTime NormalizeUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
}
