namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Outbound transport port used by <see cref="TrackerLogBackgroundFlusher"/> to ship batches
/// of <see cref="TrackerTelemetryRecord"/> to TrackerService without coupling Common to MicroServices contracts.
/// </summary>
public interface ITrackerLogBatchShipper
{
    Task<bool> ShipBatchAsync(
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken = default);
}
