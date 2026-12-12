using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;

namespace MicroServices.Account.Service.NpOn.AccountService.RedisBroadcast;

public sealed class QuerySyncBroadcastHandler(
    IServiceScopeFactory scopeFactory,
    QuerySyncBroadcastTrigger trigger,
    ILogger<QuerySyncBroadcastHandler> logger
) : BaseRedisBroadcastHandler<QuerySyncBroadcastMessage>(trigger,
    async msg =>
    {
        if (msg is not RedisBroadcastMessage<QuerySyncBroadcastMessage> syncMsg ||
            syncMsg.Value == null)
        {
            return false;
        }

        using var scope = scopeFactory.CreateScope();
        var queryCommandClient = scope.ServiceProvider.GetRequiredService<IQueryCommandClient>();
        int updated = await queryCommandClient.RefreshCodesAsync(
            syncMsg.Value.Items,
            syncMsg.Value.Codes,
            syncMsg.Value.IsFullReload);

        logger.LogInformation(
            "Synchronized L1 query cache for deploy '{DeployVersion}': refreshed {UpdatedCount} queries (fullReload={IsFullReload}).",
            syncMsg.Value.DeployVersion,
            updated,
            syncMsg.Value.IsFullReload);
        return true;
    });
