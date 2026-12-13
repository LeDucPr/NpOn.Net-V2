using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Middlewares;

/// <summary>
/// Validates inbound Bearer JWTs, enforces ISO-8601 UTC expiry and required session/account claims,
/// and populates <see cref="HttpContext.User"/>.
/// </summary>
public class TokenValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ContextService contextService)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            await next(context);
            return;
        }

        PathString path = context.Request.Path;
        bool isMediaEnablePublicDownload =
            EApplicationConfiguration.IsMediaEnablePublicDownload.GetAppSettingConfig().AsDefaultBool();
        if (isMediaEnablePublicDownload)
        {
            string downloadPath =
                EApplicationConfiguration.MediaDownloadUrlPrefix.GetAppSettingConfig().AsEmptyString();
            if (!string.IsNullOrEmpty(downloadPath) && path.StartsWithSegments(downloadPath))
            {
                await next(context);
                return;
            }
        }

        string? authorizationHeader = context.Request.Headers[HeaderNames.Authorization];
        if (string.IsNullOrEmpty(authorizationHeader) || !authorizationHeader.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            await context.Response.WriteAsync("Authorization header is missing or malformed.");
            return;
        }

        var token = authorizationHeader["Bearer ".Length..].Trim();
        if (!contextService.ValidateToken(token, out var claimsPrincipal) || claimsPrincipal == null)
        {
            context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            await context.Response.WriteAsync("Invalid or expired token.");
            return;
        }

        context.User = claimsPrincipal;
        var identity = claimsPrincipal.Identity as ClaimsIdentity;
        var createdDateClaim = identity?.FindFirst(SecurityClaimConstants.TokenCreatedUtc)?.Value;
        var minuteExpireClaim = identity?.FindFirst(SecurityClaimConstants.MinuteExpirePrefix)?.Value;

        if (string.IsNullOrEmpty(createdDateClaim) || string.IsNullOrEmpty(minuteExpireClaim))
        {
            context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            await context.Response.WriteAsync("Invalid or expired token.");
            return;
        }

        DateTime? tokenCreatedDate = createdDateClaim.FromIso8601ToDateTime();
        if (!tokenCreatedDate.HasValue || tokenCreatedDate.Value.ToUniversalTime() < DateTime.UtcNow)
        {
            context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            await context.Response.WriteAsync("Invalid or expired token.");
            return;
        }

        string? tokenSessionId = context.User.FindFirst(SecurityClaimConstants.SessionCode)?.Value;
        string? accountIdClaim = context.User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value;
        if (string.IsNullOrWhiteSpace(tokenSessionId) || string.IsNullOrWhiteSpace(accountIdClaim))
        {
            context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            await context.Response.WriteAsync("Invalid or expired token.");
            return;
        }

        var sessionClient = context.RequestServices?.GetService<IAuthenticationSessionClient>();
        if (sessionClient is not null)
        {
            AuthenticatedUserInfo? sessionInfo =
                await sessionClient.GetLogonInfoBySessionIdAsync(tokenSessionId, context.RequestAborted);
            if (sessionInfo is not null && sessionInfo.TokenStatus != SecurityClaimConstants.ActiveTokenStatus)
            {
                context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                await context.Response.WriteAsync("Session has been revoked or logged out.");
                return;
            }
        }

        await next(context);
    }
}

public static class TokenValidationMiddlewareExtensions
{
    public static IApplicationBuilder UseTokenValidation(this IApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseMiddleware<TokenValidationMiddleware>();
    }
}
