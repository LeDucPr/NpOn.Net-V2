using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Service.NpOn.IAccountService;

namespace Controllers.NpOn.SSO.Security;

/// <summary>
/// Code-First gRPC adapter implementing <see cref="IAuthenticationSessionClient"/> against
/// <see cref="IAuthenticationService"/>.
/// Registered as <c>Transient</c> so Scoped <c>GrpcHeaderConfig</c> is never captured by a Singleton.
/// </summary>
public sealed class AccountGrpcSessionClient(
    IAuthenticationService authenticationService)
    : IAuthenticationSessionClient
{
    /// <inheritdoc />
    public async Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        CommonResponse<AccountLoginRModel> reply = await authenticationService
            .GetLogonTokenBySessionId(new AccountGetLogonInfoBySessionIdQuery { SessionId = sessionId })
            .ConfigureAwait(false);

        if (!reply.Status || reply.Data is null)
        {
            return null;
        }

        AccountLoginRModel data = reply.Data;
        return new AuthenticatedUserInfo
        {
            AccountId = data.AccountId.ToString(),
            UserName = data.UserName,
            AuthType = (int)data.AuthType,
            LoginType = (int)data.LoginType,
            Permission = data.Permission.HasValue ? (long)data.Permission.Value : 0L,
            SessionId = data.SessionId,
            MinuteExpire = data.MinuteExpire,
            TokenStatus = (int)data.TokenStatus
        };
    }

    /// <inheritdoc />
    public async Task<bool> CheckLogonPermissionExceptionControllersAsync(
        string accountId,
        string controllerCode,
        bool isHasBasePermission,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(controllerCode))
        {
            return false;
        }

        CommonResponse<bool> reply = await authenticationService
            .IsValidLogonPermissionExceptionControllers(
                new AccountPermissionExceptionCachingCheckValidQuery
                {
                    AccountId = accountId,
                    ControllerCode = controllerCode,
                    IsHasBasePermission = isHasBasePermission
                })
            .ConfigureAwait(false);

        return reply.Status && reply.Data;
    }
}
