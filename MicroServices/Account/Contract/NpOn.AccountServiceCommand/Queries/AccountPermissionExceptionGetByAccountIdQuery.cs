using ProtoBuf;

namespace MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;

/// <summary>
/// Query to retrieve explicit permission exceptions for an account.
/// </summary>
[ProtoContract]
public sealed record AccountPermissionExceptionGetByAccountIdQuery : BaseAccountCommand
{
    [ProtoMember(1)] public required string AccountId { get; set; }
}