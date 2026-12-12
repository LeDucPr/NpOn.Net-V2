using Common.Extensions.NpOn.CommonMode;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

/// <summary>
/// Gateway authentication session and endpoint permission-exception verification service.
/// Delegates transport calls to <see cref="IAuthenticationSessionClient"/>.
/// </summary>
public class AuthenService(IAuthenticationSessionClient authenticationSessionClient)
{
    public Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return Task.FromResult<AuthenticatedUserInfo?>(null);

        return authenticationSessionClient.GetLogonInfoBySessionIdAsync(sessionId, cancellationToken);
    }

    public Task<AuthenticatedUserInfo?> GetLogonInfoBySessionId(string sessionId) =>
        GetLogonInfoBySessionIdAsync(sessionId);

    public Task<bool> CheckLogonPermissionExceptionControllers(
        string accountId,
        string controllerCode,
        bool isHasBasePermission,
        CancellationToken cancellationToken = default)
    {
        return authenticationSessionClient.CheckLogonPermissionExceptionControllersAsync(
            accountId.AsDefaultString(),
            controllerCode,
            isHasBasePermission,
            cancellationToken);
    }
}
