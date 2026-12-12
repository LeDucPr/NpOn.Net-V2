using MicroServices.Account.Definitions.NpOn.AccountEnum;
using System.Runtime.Serialization;

namespace Controllers.NpOn.SSO.Requests;

/// <summary>
/// Request payload to register a new user account.
/// </summary>
public sealed record AccountSignupRequest
{
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public required string UserName { get; set; }
    public required string Password { get; set; }
    public required string FullName { get; set; }
    public string? AvatarUrl { get; set; }
    public required EAuthentication AuthType { get; set; }
    public string? DeviceInfo { get; set; }
    public string? AppId { get; set; }
}

/// <summary>
/// Request payload to update account status.
/// </summary>
public sealed record AccountChangeStatusRequest
{
    public required Guid AccountId { get; set; }
    public EAccountStatus AccountStatus { get; set; }
}

/// <summary>
/// Request payload to change an account password.
/// </summary>
public sealed record ChangeAccountPasswordRequest
{
    public required Guid AccountId { get; set; }
    public string? NewPassword { get; set; }
    public EAccountStatus? AccountStatus { get; set; }
}

/// <summary>
/// Request payload to authenticate a user and obtain JWT/refresh tokens.
/// </summary>
[DataContract]
public sealed record AccountLoginRequest
{
    [DataMember(Order = 1)] public string? Email { get; set; }
    [DataMember(Order = 2)] public string? PhoneNumber { get; set; }
    [DataMember(Order = 3)] public string? UserName { get; set; }
    [DataMember(Order = 4)] public required string Password { get; set; }
    [DataMember(Order = 5)] public string? DeviceInfo { get; set; }
    [DataMember(Order = 6)] public ELoginType? LoginType { get; set; }
    [DataMember(Order = 7)] public required EAuthentication AuthType { get; set; }
    [DataMember(Order = 8)] public string? AppId { get; set; }
    [DataMember(Order = 9)] public bool? IsOldSystemAccount { get; set; } = false;
}

/// <summary>
/// Request payload to rotate an active session using a refresh token.
/// </summary>
public sealed record AccountRefreshTokenRequest
{
    public required string RefreshToken { get; set; }
    public string? DeviceInfo { get; set; }
    public ELoginType? LoginType { get; set; }
    public required EAuthentication AuthType { get; set; }
    public string? ReturnUrl { get; set; }
}

/// <summary>
/// Request payload for logging out of the current session.
/// </summary>
public sealed record AccountLogoutRequest
{
    // public string? DeviceInfo { get; set; }
    // public required EAuthentication AuthType { get; set; }
}