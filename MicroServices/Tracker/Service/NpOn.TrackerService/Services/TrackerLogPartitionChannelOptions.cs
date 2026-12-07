using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

/// <summary>
/// Named constants and partition configuration for 3-partition Tracker log ingestion.
/// </summary>
public static class TrackerLogPartitionChannelOptions
{
    public const int ErrorCap = 30_000;
    public const int WarningCap = 30_000;
    public const int NormalCap = 100_000;

    public const int ErrorBatchSize = 500;
    public const int ErrorBatchIntervalMs = 250;
    public const int ErrorWorkerCount = 2;

    public const int WarningBatchSize = 1_000;
    public const int WarningBatchIntervalMs = 500;
    public const int WarningWorkerCount = 2;

    public const int NormalBatchSize = 5_000;
    public const int NormalBatchIntervalMs = 500;
    public const int NormalWorkerCount = 4;

    public const string ErrorKafkaTopic = "npon.logs.error";
    public const string WarningKafkaTopic = "npon.logs.warning";
    public const string NormalKafkaTopic = "npon.logs.normal";

    public static int GetCapacity(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => ErrorCap,
        ETrackerSeverityBucket.Warning => WarningCap,
        _ => NormalCap
    };

    public static int GetBatchSize(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => ErrorBatchSize,
        ETrackerSeverityBucket.Warning => WarningBatchSize,
        _ => NormalBatchSize
    };

    public static TimeSpan GetFlushInterval(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => TimeSpan.FromMilliseconds(ErrorBatchIntervalMs),
        ETrackerSeverityBucket.Warning => TimeSpan.FromMilliseconds(WarningBatchIntervalMs),
        _ => TimeSpan.FromMilliseconds(NormalBatchIntervalMs)
    };

    public static int GetWorkerCount(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => ErrorWorkerCount,
        ETrackerSeverityBucket.Warning => WarningWorkerCount,
        _ => NormalWorkerCount
    };

    public static string GetKafkaTopic(ETrackerSeverityBucket bucket) => bucket switch
    {
        ETrackerSeverityBucket.Error => ErrorKafkaTopic,
        ETrackerSeverityBucket.Warning => WarningKafkaTopic,
        _ => NormalKafkaTopic
    };
}
