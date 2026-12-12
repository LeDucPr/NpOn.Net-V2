using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using ProtoBuf;

namespace MicroServices.Account.Contracts.NpOn.AccountServiceCommand;

/// <summary>
/// Abstract base record for AccountService asynchronous broker events.
/// </summary>
[ProtoContract]
[ProtoInclude(100, typeof(AccountSaveLoginEvent))]
public abstract record BaseAccountCommonEvent : CommonMessageContent
{
}