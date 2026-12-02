namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Non-blocking fire-and-forget telemetry publisher contract.
/// </summary>
public interface ITrackerLogPublisher
{
    /// <summary>
    /// Enqueues a telemetry record into its severity-partitioned bounded channel without blocking or throwing.
    /// </summary>
    bool TryPublish(TrackerTelemetryRecord record);

    /// <summary>
    /// Returns the number of records dropped from the specified severity partition.
    /// </summary>
    long GetDroppedCount(ETrackerPipelineSeverity severity);
}
