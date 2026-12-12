namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Non-blocking fire-and-forget telemetry publisher contract.
/// </summary>
public interface ITrackerLogPublisher
{
    bool TryPublish(TrackerTelemetryRecord record);
    long GetDroppedCount(ETrackerPipelineSeverity severity);
}
