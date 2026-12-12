using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;

/// <summary>
/// Read model summarizing the outcome of a <c>BulkSyncQueries</c> operation.
/// </summary>
[ProtoContract]
public sealed record BulkSyncQueriesRModel : BaseQueryRModel
{
    [ProtoMember(1)] public int SyncedCount { get; set; }
    [ProtoMember(2)] public string DeployVersion { get; set; } = string.Empty;
    [ProtoMember(3)] public int BroadcastReceivers { get; set; }
}
