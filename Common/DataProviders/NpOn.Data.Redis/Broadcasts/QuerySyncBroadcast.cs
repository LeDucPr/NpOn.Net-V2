using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;

public sealed record QuerySyncItem(string Code, EDb DbType);

public static class QuerySyncBroadcastConstant
{
    public const string QuerySyncChannel = "NpOn.QueryService.QuerySync";
}

public sealed class QuerySyncBroadcastMessage
{
    public QuerySyncItem[]? Items { get; set; }
    public string[]? Codes { get; set; }
    public string DeployVersion { get; set; } = string.Empty;
    public bool IsFullReload { get; set; }
    public DateTime PublishedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UtcTimestamp
    {
        get => PublishedAtUtc;
        set => PublishedAtUtc = value;
    }
}

public sealed class QuerySyncBroadcastTrigger : BaseRedisBaseBroadcastTrigger<QuerySyncBroadcastMessage>
{
    public override string Channel => QuerySyncBroadcastConstant.QuerySyncChannel;
}
