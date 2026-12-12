using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceCommand;

/// <summary>
/// Abstract base record for all QueryService gRPC commands and queries.
/// </summary>
[ProtoContract]
[ProtoInclude(100, typeof(TblFldExecutionCommand))]
[ProtoInclude(200, typeof(DomainActionCommand))]
[ProtoInclude(300, typeof(BulkSyncQueriesCommand))]
public abstract record BaseQueryCommand : CommonAbsQuery
{
    [ProtoMember(1)] public override bool Status { get; set; }
    [ProtoMember(2)] public override EErrorCode? ErrorCode { get; set; }
    [ProtoMember(3)] public override string? Object { get; set; }
    [ProtoMember(4)] public sealed override DateTime QueryUtcTime { get; init; } = DateTime.UtcNow;
}
