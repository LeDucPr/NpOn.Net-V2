using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using ProtoBuf;

namespace MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains;

[ProtoContract]
[TableLoader("acc_srv_account")]
[Saga(AutoOcc = false, EmitOutboxByDefault = true, EmitAuditByDefault = true)]
public record Account : BaseAccountDomain
{
    [ProtoMember(1)]
    [Field("id")]
    [Pk("id")]
    public Guid Id { get; set; }

    [ProtoMember(2)] [Field("username")] public string UserName { get; set; }
    [ProtoMember(3)] [Field("password")] [SagaIgnore] public string Password { get; set; }
    [ProtoMember(4)] [Field("full_name")] public string? FullName { get; set; }

    [ProtoMember(5)]
    [Field("phone_number")]
    [SagaMask(ESagaMaskMode.KeepLast4)]
    public string? PhoneNumber { get; set; }

    [ProtoMember(6)] [Field("avatar_url")] public string? AvatarUrl { get; set; }
    [ProtoMember(7)] [Field("permission")] public EPermission? Permission { get; set; }
    [ProtoMember(8)] [Field("email")] public string? Email { get; set; }
    [ProtoMember(9)] [Field("created_at")] public DateTime? CreatedAt { get; set; }

    [ProtoMember(10)]
    [Field("updated_at")]
    public DateTime? UpdatedAt { get; set; }

    [ProtoMember(11)] [Field("status")] public EAccountStatus Status { get; set; }

    public Account()
    {
    }

    public Account(AccountRModel accountRModel)
    {
        Id = accountRModel.Id;
        UserName = accountRModel.UserName;
        Password = accountRModel.Password;
        FullName = accountRModel.FullName;
        PhoneNumber = accountRModel.PhoneNumber;
        AvatarUrl = accountRModel.AvatarUrl;
        Permission = accountRModel.Permission;
        Email = accountRModel.Email;
        Status = accountRModel.Status;
        CreatedAt = accountRModel.CreatedAt;
        UpdatedAt = accountRModel.UpdatedAt;
    }

    public Account(AccountSignupCommand command)
    {
        Id = IndexerMode.CreateGuid();
        UserName = command.UserName;
        Password = command.Password;
        FullName = command.FullName;
        PhoneNumber = command.PhoneNumber;
        AvatarUrl = command.AvatarUrl;
        Permission = EPermission.User;
        Email = command.Email;
        Status = EAccountStatus.Active;
        CreatedAt = DateTime.Now;
        // UpdatedAt = DateTime.Now;
    }

    public Account(AccountSyncFromOldSystemCommand command)
    {
        Id = command.AccountId;
        UserName = command.UserName;
        Password = command.HashPassword;
        FullName = command.FullName;
        PhoneNumber = command.PhoneNumber;
        CreatedAt = command.CreatedAt;
        AvatarUrl = command.AvatarUrl?.ToString();
        Permission = command.Permission;
        Email = command.Email;
        Status = command.AccountStatus ?? EAccountStatus.Active;
        CreatedAt = DateTime.Now;
        UpdatedAt = DateTime.Now;
    }

    public void ChangeStatus(AccountSetStatusCommand changeStatusCommand)
    {
        Status = changeStatusCommand.AccountStatus;
        UpdatedAt = DateTime.Now;
    }

    public void ChangeNewPassword(AccountChangePasswordCommand command)
    {
        Password = command.NewPassword;
        UpdatedAt = DateTime.Now;
    }
}