using System.Collections.Concurrent;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

/// <summary>
/// Request-scoped HTTP security context providing authenticated user metadata, JWT token validation,
/// client IP extraction, and canonical controller-action code formatting.
/// </summary>
public class ContextService(
    ILogger<ContextService> logger,
    IHttpContextAccessor? httpContextAccessor,
    ILogAction logAction)
{
    [ThreadStatic]
    private static JwtSecurityTokenHandler? s_tokenHandler;

    private static readonly ConcurrentDictionary<string, SymmetricSecurityKey> s_signingKeyCache =
        new(StringComparer.Ordinal);

    public readonly ILogAction LogAction = logAction;

    private static JwtSecurityTokenHandler GetTokenHandler() =>
        s_tokenHandler ??= new JwtSecurityTokenHandler();

    public string GetIp()
    {
        var result = string.Empty;
        try
        {
            var headers = httpContextAccessor?.HttpContext?.Request.Headers;
            if (headers != null)
            {
                var forwardedHeader = headers["X-FORWARDED-FOR"];
                if (!string.IsNullOrEmpty(forwardedHeader))
                    result = forwardedHeader.FirstOrDefault();
            }

            if (string.IsNullOrEmpty(result) &&
                httpContextAccessor?.HttpContext?.Connection.RemoteIpAddress != null)
            {
                result = httpContextAccessor.HttpContext.Connection.RemoteIpAddress.ToString();
            }
        }
        catch
        {
            return string.Empty;
        }

        if (result != null && result.Equals("::1", StringComparison.InvariantCultureIgnoreCase))
            result = "127.0.0.1";

        return result.AsDefaultString();
    }

    public string? GetAccountIdAsString()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        return user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value.AsDefaultString();
    }

    public Guid? GetAccountIdAsGuid()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        return user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value.AsDefaultGuid();
    }

    public AuthenticatedUserInfo? UserInfo()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        string? sessionId = GetSessionKey();
        string? accountId = user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value;
        if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(accountId))
            return null;

        long permissionMask = 0;
        string? rawPermission = user.FindFirst(SecurityClaimConstants.Permission)?.Value;
        if (!string.IsNullOrWhiteSpace(rawPermission))
            long.TryParse(rawPermission, NumberStyles.Integer, CultureInfo.InvariantCulture, out permissionMask);

        return new AuthenticatedUserInfo
        {
            AccountId = accountId,
            UserName = user.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value ?? string.Empty,
            AuthType = SecurityClaimConstants.DefaultWebAppAuthType,
            LoginType = user.FindFirst(SecurityClaimConstants.LoginTypeEnumCode)?.Value.AsDefaultInt()
                        ?? SecurityClaimConstants.DefaultLoginType,
            Permission = permissionMask,
            SessionId = sessionId,
            MinuteExpire = user.FindFirst(SecurityClaimConstants.MinuteExpirePrefix)?.Value.AsDefaultInt() ?? 0,
            TokenStatus = SecurityClaimConstants.ActiveTokenStatus
        };
    }

    public AuthenticatedUserInfo UserInfoRequired()
    {
        return UserInfo()
               ?? throw new UnauthorizedAccessException("Authenticated user context is missing or incomplete.");
    }

    public string? GetSessionKey() =>
        httpContextAccessor?.HttpContext?.User.FindFirst(SecurityClaimConstants.SessionCode)?.Value;

    public bool ValidateToken(string token, out ClaimsPrincipal? claimsPrincipal) =>
        ValidateTokenInternal(token, validateLifetime: true, out claimsPrincipal);

    public bool TryValidateTokenIgnoringLifetime(string token, out ClaimsPrincipal? claimsPrincipal) =>
        ValidateTokenInternal(token, validateLifetime: false, out claimsPrincipal);

    private bool ValidateTokenInternal(string token, bool validateLifetime, out ClaimsPrincipal? claimsPrincipal)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            claimsPrincipal = null;
            return false;
        }

        string secret = EApplicationConfiguration.JwtTokensKey.GetAppSettingConfig().AsDefaultString();
        var mySecurityKey = s_signingKeyCache.GetOrAdd(
            secret,
            static key => new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)));
        string[] validIssuers = EApplicationConfiguration.ValidIssuers.GetAppSettingConfig()
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        string[] validAudiences = EApplicationConfiguration.ValidAudiences.GetAppSettingConfig()
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        bool isUseValidIssuers = validIssuers.Length > 0;
        bool isUseValidAudiences = validAudiences.Length > 0;

        try
        {
            claimsPrincipal = GetTokenHandler().ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = mySecurityKey,
                ValidateIssuer = isUseValidIssuers,
                ValidateAudience = isUseValidAudiences,
                ValidIssuers = isUseValidIssuers ? validIssuers : null,
                ValidAudiences = isUseValidAudiences ? validAudiences : null,
                ValidateLifetime = validateLifetime,
                ClockSkew = TimeSpan.FromSeconds(5)
            }, out _);
            return true;
        }
        catch (Exception exception)
        {
            claimsPrincipal = null;
            logger.LogWarning(exception, "{Message}", exception.Message);
            return false;
        }
    }

    public string RefererUrl()
    {
        if (httpContextAccessor?.HttpContext?.Request is null)
            return string.Empty;

        return httpContextAccessor.HttpContext.Request.GetTypedHeaders().Referer?.OriginalString ?? string.Empty;
    }

    public string LanguageId
    {
        get
        {
            var lang = httpContextAccessor?.HttpContext?.Request.Headers[SecurityClaimConstants.HeaderLanguage]
                .AsDefaultString();
            return string.IsNullOrEmpty(lang) ? SecurityClaimConstants.DefaultLang : lang;
        }
    }

    public string ClientId =>
        httpContextAccessor?.HttpContext?.Request.Headers[SecurityClaimConstants.SessionCode].AsDefaultString()
        ?? string.Empty;

    public void Set404()
    {
        if (httpContextAccessor?.HttpContext != null)
            httpContextAccessor.HttpContext.Response.StatusCode = (int)HttpStatusCode.NotFound;
    }

    public HttpRequest Request() =>
        httpContextAccessor?.HttpContext?.Request
        ?? throw new InvalidOperationException("No active HttpContext is available.");

    public HttpResponse Response() =>
        httpContextAccessor?.HttpContext?.Response
        ?? throw new InvalidOperationException("No active HttpContext is available.");

    public string GenControllerCodeFormula(string hostCode, string controller, string action) =>
        $"{hostCode}.{controller}.{action}";
}
