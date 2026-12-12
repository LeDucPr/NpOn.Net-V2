using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class AuthorizationExtensions
{
    public static IServiceCollection AddNpOnEdgeAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization(options =>
        {
            var defaultPolicy = new AuthorizationPolicyBuilder(
                    JwtBearerDefaults.AuthenticationScheme,
                    CookieAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();
            options.DefaultPolicy = defaultPolicy;
        });

        return services;
    }

    [Obsolete("Use fluent AddNpOn* / Add* builder extensions instead.")]
    public static IServiceCollection UseDefaultAuthorizationMode(this IServiceCollection services) =>
        services.AddNpOnEdgeAuthorization();
}
