using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Definitions.NpOn.ShareAccountConstant;
using Microsoft.IdentityModel.Tokens;
using NpOn.Protos.Account.V1;

// using System.Reflection.Metadata;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

public class ContextService(
    ILogger<ContextService> logger,
    IHttpContextAccessor? httpContextAccessor,
    IServiceProvider serviceProvider,
    // RabbitMqConnectionPool rabbitMqConnectionPool,
    AuthenService authenService,
    ILogAction logAction
)
{
    // EApplicationConfiguration.RabbitMqHost.GetAppSettingConfig().AsDefaultString();
    private readonly IServiceProvider _serviceProvider =
        httpContextAccessor?.HttpContext?.RequestServices ?? serviceProvider;

    // public readonly RabbitMqConnectionPool RabbitMqConnectionPool = rabbitMqConnectionPool;
    public readonly ILogAction LogAction = logAction;

    public string GetIp()
    {
        var result = string.Empty;
        try
        {
            //first try to get IP address from the forwarded header
            if (httpContextAccessor?.HttpContext?.Request.Headers != null)
            {
                //the X-Forwarded-For (XFF) HTTP header field is a de facto standard for identifying the originating IP address of a client
                //connecting to a web server through an HTTP proxy or load balancer
                var forwardedHttpHeaderKey = "X-FORWARDED-FOR";
                var forwardedHeader = httpContextAccessor.HttpContext.Request.Headers[forwardedHttpHeaderKey];
                if (!string.IsNullOrEmpty(forwardedHeader))
                    result = forwardedHeader.FirstOrDefault();
            }

            // if this header not exists try get connection remote IP address
            if (string.IsNullOrEmpty(result) &&
                httpContextAccessor?.HttpContext?.Connection.RemoteIpAddress != null)
                result = httpContextAccessor.HttpContext.Connection.RemoteIpAddress.ToString();
        }
        catch
        {
            return string.Empty;
        }

        if (result != null && result.Equals("::1", StringComparison.InvariantCultureIgnoreCase))
            result = "127.0.0.1"; // if null using localhost 
        return result.AsDefaultString();
    }

    #region user info

    public string? GetAccountIdAsString()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;
        // private AuthenticationService.CreateToken
        return user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value.AsDefaultString();
    }

    public Guid? GetAccountIdAsGuid()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;
        // private AuthenticationService.CreateToken
        return user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value.AsDefaultGuid();
    }

    public AccountLoginRModel? UserInfo()
    {
        var user = httpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        string? sessionId = GetSessionKey();
        string? accountId = user.FindFirst(JwtRegisteredClaimNames.Sid)?.Value;
        if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(accountId))
            return null;

        return new AccountLoginRModel
        {
            AccountId = accountId,
            UserName = user.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value ?? string.Empty,
            Password = string.Empty,
            AuthType = (int)EAuthentication.WebApp,
            LoginType = user.FindFirst(ContextServiceCode.LoginTypeEnumCode)?.Value.AsDefaultInt() ?? (int)ELoginType.Default,
            Permission = user.FindFirst(ContextServiceCode.Permission)?.Value is { Length: > 0 } p && long.TryParse(p, out var permVal)
                ? permVal
                : 0,
            SessionId = sessionId,
            MinuteExpire = user.FindFirst(ContextServiceCode.MinuteExpirePrefix)?.Value.AsDefaultInt() ?? 0,
            TokenStatus = (int)ETokenStatus.Active
        };
    }

    public AccountLoginRModel UserInfoRequired()
    {
        var userInfo = UserInfo();
        if (userInfo == null)
        {
            throw new Exception("user info is null 3");
        }

        return userInfo;
    }

    public AccountLoginRModel? UserInfoBySessionId(string sessionId)
    {
        var userInfo = authenService.GetLoginInfoSync(sessionId);
        return userInfo;
    }

    #endregion user info

    public string? GetSessionKey()
    {
        return httpContextAccessor?.HttpContext?.User.FindFirst(ContextServiceCode.SessionCode)?.Value;
    }

    public T GetRequiredService<T>() where T : notnull
    {
        return _serviceProvider.GetRequiredService<T>();
    }

    public bool ValidateToken(string token, out ClaimsPrincipal? claimsPrincipal) =>
        ValidateTokenInternal(token, validateLifetime: true, out claimsPrincipal);

    public bool TryValidateTokenIgnoringLifetime(string token, out ClaimsPrincipal? claimsPrincipal) =>
        ValidateTokenInternal(token, validateLifetime: false, out claimsPrincipal);

    private bool ValidateTokenInternal(string token, bool validateLifetime, out ClaimsPrincipal? claimsPrincipal)
    {
        var mySecret =
            Encoding.UTF8.GetBytes(EApplicationConfiguration.JwtTokensKey.GetAppSettingConfig().AsDefaultString());
        var mySecurityKey = new SymmetricSecurityKey(mySecret);
        string[] validIssuers = EApplicationConfiguration.ValidIssuers.GetAppSettingConfig()
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        string[] validAudiences = EApplicationConfiguration.ValidAudiences.GetAppSettingConfig()
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        bool isUseValidIssuers = validIssuers.Length > 0;
        bool isUseValidAudiences = validAudiences.Length > 0;

        var tokenHandler = new JwtSecurityTokenHandler();
        try
        {
            claimsPrincipal = tokenHandler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = mySecurityKey,
                ValidateIssuer = isUseValidIssuers,
                ValidateAudience = isUseValidAudiences,
                ValidIssuers = isUseValidIssuers ? validIssuers : null,
                ValidAudiences = isUseValidAudiences ? validAudiences : null,
                ValidateLifetime = validateLifetime,
                ClockSkew = TimeSpan.FromSeconds(5),
            }, out SecurityToken validatedToken);
        }
        catch (Exception exception)
        {
            claimsPrincipal = null;
            logger.LogWarning(exception, "{Message}", exception.Message);
            return false;
        }

        return true;
    }

    public string RefererUrl()
    {
        if (httpContextAccessor?.HttpContext?.Request is null)
        {
            return string.Empty;
        }

        return httpContextAccessor.HttpContext.Request.GetTypedHeaders().Referer?.OriginalString ?? string.Empty;
    }

    public string LanguageId
    {
        get
        {
            var lang = (httpContextAccessor?.HttpContext?.Request.Headers[ContextServiceCode.HeaderLanguage])
                .AsDefaultString();
            if (string.IsNullOrEmpty(lang))
            {
                return ContextServiceCode.DefaultLang;
            }

            return lang;
        }
    }

    private string CheckAndReturnHeaderFromSession() // clientId
    {
        var clientId = (httpContextAccessor?.HttpContext?.Request.Headers[ContextServiceCode.SessionCode])
            .AsDefaultString();
        return clientId; // maybe null => empty string
    }

    public string ClientId => CheckAndReturnHeaderFromSession();

    public void Set404()
    {
        httpContextAccessor!.HttpContext!.Response.StatusCode = (int)HttpStatusCode.NotFound;
    }

    public HttpRequest Request()
    {
        return httpContextAccessor!.HttpContext!.Request;
    }

    public HttpResponse Response()
    {
        return httpContextAccessor!.HttpContext!.Response;
    }

    public string GenControllerCodeFormula(string hostCode, string controller, string action)
        => $"{hostCode}.{controller}.{action}";
}