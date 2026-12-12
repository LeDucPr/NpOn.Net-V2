using ProtoBuf;

namespace MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;

/// <summary>
/// Query to search account groups with pagination filters.
/// </summary>
[ProtoContract]
public sealed record AccountGroupSearchQuery : BaseAccountCommand
{
    [ProtoMember(1)] public string? Keyword { get; set; }
    [ProtoMember(2)] public string? Leader { get; set; }
    [ProtoMember(3)] public int PageSize { get; set; }
    [ProtoMember(4)] public int PageIndex { get; set; }
}