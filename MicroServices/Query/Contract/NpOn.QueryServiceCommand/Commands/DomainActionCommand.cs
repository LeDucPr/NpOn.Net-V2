using Common.Extensions.NpOn.CommonEnums;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;

/// <summary>
/// Command to execute a repository action (Add, Update, Delete, Merge) on serialized domain entities.
/// </summary>
[ProtoContract]
public sealed record DomainActionCommand : BaseQueryCommand
{
    [ProtoMember(1)] public required ERepositoryAction ActionType { get; set; }

    [ProtoMember(2)] public required Type DomainType { get; set; }
    [ProtoMember(3)] public byte[]? Payload { get; set; }
}
