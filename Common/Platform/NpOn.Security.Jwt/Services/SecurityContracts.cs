namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

/// <summary>
/// Canonical JWT claim names and default authentication constants shared across gateway security components
/// without coupling to account-service-specific enums or proto contracts.
/// </summary>
public static class SecurityClaimConstants
{
    public const string SessionCode = "NpOn.Sesion.Code";
    public const string LoginTypeEnumCode = "LoginType";
    public const string Permission = "PermissionSession";
    public const string SessionIdPrefix = "SESSIONID";
    public const string MinuteExpirePrefix = "MinuteExpire";
    public const string TokenCreatedUtc = "TokenCreatedUtc";
    public const string HeaderLanguage = "language";
    public const string DefaultLang = "vi";
    public const int DefaultWebAppAuthType = 2;
    public const int DefaultLoginType = 1;
    public const int ActiveTokenStatus = 1;
}

/// <summary>
/// Neutral representation of an authenticated user extracted from JWT claims or session lookup.
/// </summary>
public sealed record AuthenticatedUserInfo
{
    public string AccountId { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public int AuthType { get; init; }
    public int LoginType { get; init; }
    public long Permission { get; init; }
    public string SessionId { get; init; } = string.Empty;
    public int MinuteExpire { get; init; }
    public int TokenStatus { get; init; }
}

/// <summary>
/// Neutral descriptor representing a controller endpoint and its required permission bitmask.
/// </summary>
public sealed record ControllerPermissionDescriptor
{
    public required string HostCode { get; init; }
    public required string VersionId { get; init; }
    public required string ControllerName { get; init; }
    public long Permission { get; init; }
    public string Description { get; init; } = string.Empty;
    public long RequiredPermission { get; init; }
}

/// <summary>
/// Result returned by <see cref="IPermissionControllerSyncClient"/> operations.
/// </summary>
public readonly record struct PermissionSyncResult(bool Status, IReadOnlyList<string> ErrorMessages);

/// <summary>
/// Port abstracting remote authentication session and permission-exception validation
/// so security middleware in <c>NpOn.Security.Jwt</c> never depends on <c>MicroServices.Account</c>.
/// </summary>
public interface IAuthenticationSessionClient
{
    Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(
        string sessionId,
        CancellationToken cancellationToken = default);

    Task<bool> CheckLogonPermissionExceptionControllersAsync(
        string accountId,
        string controllerCode,
        bool isHasBasePermission,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Port abstracting controller endpoint permission synchronization and stale version cleanup.
/// </summary>
public interface IPermissionControllerSyncClient
{
    Task<PermissionSyncResult> SyncPermissionWithControllerAsync(
        IReadOnlyList<ControllerPermissionDescriptor> items,
        CancellationToken cancellationToken = default);

    Task<PermissionSyncResult> ClearOldControllersVersionAsync(
        string hostCode,
        string versionId,
        CancellationToken cancellationToken = default);
}
