using ProtoBuf;

namespace MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;

/// <summary>
/// Query to fetch active profile details for a single account.
/// </summary>
[ProtoContract]
public sealed record AccountInfoGetByAccountIdQuery : BaseAccountCommand
{
    [ProtoMember(1)] public required string AccountId { get; set; }
}

/// <summary>
/// Query to fetch active profile details for a batch of account identifiers.
/// </summary>
[ProtoContract]
public sealed record AccountInfoGetByAccountIdsQuery : BaseAccountCommand
{
    [ProtoMember(1)] public required Guid[]? AccountIds { get; set; }
}
