using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.QueryProtoClient;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.BroadcastHandlers;

public sealed class TrackerQuerySyncBroadcastHandler(
    IServiceScopeFactory scopeFactory,
    QuerySyncBroadcastTrigger trigger,
    ILogger<TrackerQuerySyncBroadcastHandler> logger
) : BaseRedisBroadcastHandler<QuerySyncBroadcastMessage>(trigger,
    async msg =>
    {
        if (msg is not RedisBroadcastMessage<QuerySyncBroadcastMessage> syncMsg ||
            syncMsg.Value == null)
        {
            return false;
        }

        using var scope = scopeFactory.CreateScope();
        var queryCommandClient = scope.ServiceProvider.GetRequiredService<ITrackerQueryCommandClient>();
        int updated = await queryCommandClient.RefreshCodesAsync(
            syncMsg.Value.Items,
            syncMsg.Value.Codes,
            syncMsg.Value.IsFullReload);

        logger.LogInformation(
            "Synchronized Tracker L1 query cache for deploy '{DeployVersion}': refreshed {UpdatedCount} queries (fullReload={IsFullReload}).",
            syncMsg.Value.DeployVersion,
            updated,
            syncMsg.Value.IsFullReload);
        return true;
    });
