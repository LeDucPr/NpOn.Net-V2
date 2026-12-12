using System.Net;
using System.Text;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using SameSiteMode = Microsoft.AspNetCore.Http.SameSiteMode;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class AuthenticationExtensions
{
    /// <summary>
    /// Configures dual Cookie + JWT Bearer authentication policy for HTTP edge gateways.
    /// </summary>
    public static IServiceCollection AddNpOnEdgeAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = "BearerOrCookie";
                options.DefaultChallengeScheme = "BearerOrCookie";
            })
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy =
                    EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool()
                        ? CookieSecurePolicy.SameAsRequest
                        : CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.Name =
                    EApplicationConfiguration.CookieAuthenName.GetAppSettingConfig().AsDefaultString();
                options.LoginPath = string.Empty;
                options.LogoutPath = string.Empty;
                options.AccessDeniedPath = string.Empty;

                string cookieDomain = EApplicationConfiguration.CookieDomain.GetAppSettingConfig().AsDefaultString();
                if (cookieDomain.Length > 0)
                    options.Cookie.Domain = cookieDomain;

                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                    return Task.CompletedTask;
                };
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                string jwtKey = EApplicationConfiguration.JwtTokensKey.GetAppSettingConfig().AsDefaultString();
                byte[] key = Encoding.UTF8.GetBytes(jwtKey);
                string[] validIssuers = EApplicationConfiguration.ValidIssuers.GetAppSettingConfig()
                    ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
                string[] validAudiences = EApplicationConfiguration.ValidAudiences.GetAppSettingConfig()
                    ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

                bool isUseValidIssuers = validIssuers.Length > 0;
                bool isUseValidAudiences = validAudiences.Length > 0;

                options.RequireHttpsMetadata = !EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool();
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = isUseValidIssuers,
                    ValidateAudience = isUseValidAudiences,
                    ValidIssuers = isUseValidIssuers ? validIssuers : null,
                    ValidAudiences = isUseValidAudiences ? validAudiences : null,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(5)
                };
            })
            .AddPolicyScheme("BearerOrCookie", "Bearer or Cookie", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    string? authorization = context.Request.Headers[HeaderNames.Authorization];
                    if (!string.IsNullOrEmpty(authorization) && authorization.StartsWith("Bearer ", StringComparison.Ordinal))
                        return JwtBearerDefaults.AuthenticationScheme;

                    return CookieAuthenticationDefaults.AuthenticationScheme;
                };
            });

        return services;
    }

    [Obsolete("Use fluent AddNpOn* / Add* builder extensions instead.")]
    public static IServiceCollection UseDefaultAuthenticationMode(this IServiceCollection services) =>
        services.AddNpOnEdgeAuthentication();
}
