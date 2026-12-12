using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;

/// <summary>
/// Fluent builder for registering JWT validation services and inverted session/permission port adapters.
/// </summary>
public interface INpOnJwtSecurityBuilder
{
    IServiceCollection Services { get; }

    INpOnJwtSecurityBuilder AddSessionClient<TClient>()
        where TClient : class, IAuthenticationSessionClient;

    INpOnJwtSecurityBuilder AddPermissionSyncClient<TClient>()
        where TClient : class, IPermissionControllerSyncClient;
}

internal sealed class NpOnJwtSecurityBuilder(IServiceCollection services) : INpOnJwtSecurityBuilder
{
    public IServiceCollection Services { get; } = services;

    public INpOnJwtSecurityBuilder AddSessionClient<TClient>()
        where TClient : class, IAuthenticationSessionClient
    {
        // Registered as Transient (never Singleton) to avoid Captive Dependency against Scoped GrpcHeaderConfig.
        Services.TryAddTransient<IAuthenticationSessionClient, TClient>();
        return this;
    }

    public INpOnJwtSecurityBuilder AddPermissionSyncClient<TClient>()
        where TClient : class, IPermissionControllerSyncClient
    {
        // Registered as Transient (never Singleton) to avoid Captive Dependency against Scoped GrpcHeaderConfig.
        Services.TryAddTransient<IPermissionControllerSyncClient, TClient>();
        return this;
    }
}

/// <summary>
/// Dependency injection extensions for <c>NpOn.Security.Jwt</c>.
/// </summary>
public static class UseTokenValidatorExtensions
{
    /// <summary>
    /// Registers JWT context, authentication, permission sync, and controller logging services,
    /// returning a fluent <see cref="INpOnJwtSecurityBuilder"/> to attach concrete session and sync adapters.
    /// </summary>
    public static INpOnJwtSecurityBuilder AddNpOnJwtSecurity(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddTransient<AuthenticationToken>();
        services.TryAddTransient<ContextService>();
        services.TryAddTransient<AuthenService>();
        services.TryAddTransient<PermissionService>();
        services.TryAddSingleton<ILogAction, LogAction>();

        return new NpOnJwtSecurityBuilder(services);
    }

    /// <summary>
    /// Compatibility wrapper delegating to <see cref="AddNpOnJwtSecurity"/>.
    /// </summary>
    [Obsolete("Use AddNpOnJwtSecurity() instead.")]
    public static IServiceCollection UseTokenValidatorDefaultMode(this IServiceCollection services)
    {
        services.AddNpOnJwtSecurity();
        return services;
    }
}
