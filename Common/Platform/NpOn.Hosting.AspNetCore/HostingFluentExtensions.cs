using System.Text.Json.Serialization;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NpOn.CommonGrpcCall;

namespace Common.Applications.NpOn.CommonApplication;

/// <summary>
/// Fluent DI and pipeline registration extensions for lightweight gRPC workers and HTTP edge hosts.
/// </summary>
public static class HostingFluentExtensions
{
    /// <summary>
    /// Validates production secret configuration immediately during service registration and fails fast if
    /// default development credentials or weak keys are active outside development mode.
    /// </summary>
    /// <param name="services">The DI service collection.</param>
    /// <param name="configuration">Configuration root or section to validate.</param>
    /// <param name="hostEnvironment">Optional ASP.NET Core host environment fallback.</param>
    /// <param name="requireJwtSigningKey">
    /// <see langword="true"/> for hosts that issue or validate user JWTs (HTTP edge gateways or AccountService).
    /// </param>
    /// <returns>The same <see cref="IServiceCollection"/> instance for fluent chaining.</returns>
    public static IServiceCollection AddNpOnProductionSecretGuard(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? hostEnvironment = null,
        bool requireJwtSigningKey = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        ProductionSecretGuard.ValidateOrThrow(configuration, hostEnvironment, requireJwtSigningKey);
        return services;
    }

    /// <summary>
    /// Registers lightweight core services required by internal gRPC worker hosts without MVC/CORS/Cookie bloat.
    /// </summary>
    public static IServiceCollection AddNpOnGrpcWorker(
        this IServiceCollection services,
        IConfiguration? configuration = null,
        IHostEnvironment? hostEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (configuration != null)
        {
            string? appName = configuration.ResolveConfigValue(EApplicationConfiguration.AppName);
            bool requireJwtSigningKey =
                string.Equals(appName?.Trim(), "AccountService", StringComparison.OrdinalIgnoreCase);
            ProductionSecretGuard.ValidateOrThrow(configuration, hostEnvironment, requireJwtSigningKey);
        }

        services.AddHttpContextAccessor();
        services.AddNpOnLogging(configuration);
        return services;
    }

    /// <summary>
    /// Registers full HTTP edge services (MVC JSON options with <see cref="GuidEmptyAsNullConverter"/>,
    /// ForwardedHeaders, ResponseCompression, DataProtection, Edge Auth, CORS, and RateLimiter).
    /// </summary>
    public static IServiceCollection AddNpOnHttpEdge(
        this IServiceCollection services,
        IConfiguration? configuration = null,
        IHostEnvironment? hostEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (configuration != null)
        {
            ProductionSecretGuard.ValidateOrThrow(configuration, hostEnvironment, requireJwtSigningKey: true);
        }

        services.AddHttpContextAccessor();
        services
            .AddNpOnLogging(configuration)
            .AddNpOnForwardedHeaders()
            .AddNpOnResponseCompression()
            .AddDefaultDataProtection()
            .AddNpOnEdgeAuthorization()
            .AddNpOnEdgeAuthentication()
            .AddNpOnCors();

        services.AddCors();
        services.AddRateLimiter(CommonProgram.ConfigureDefaultRateLimiter);
        services.AddControllers().AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.JsonSerializerOptions.Converters.Add(new GuidEmptyAsNullConverter());
        });

        return services;
    }

    /// <summary>
    /// Configures the lightweight request pipeline for internal gRPC workers (routing, inter-service gRPC auth, root probe).
    /// </summary>
    public static WebApplication UseNpOnGrpcWorker(
        this WebApplication app,
        EInterServiceIdentity[]? allowedIdentities = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(async (ctx, next) =>
        {
            if (ctx.Connection.RemoteIpAddress != null)
                ctx.Items[DefaultHeaderConstant.RawRemoteIpContextItemKey] = ctx.Connection.RemoteIpAddress;
            await next().ConfigureAwait(false);
        });

        app.UseRouting();

        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
            bool requireAuth = EApplicationConfiguration.InterServiceRequireAuth.GetAppSettingConfig().AsDefaultBool(true);
            string trustDomain = InterServiceAuthConfigHelper.GetServiceMeshTrustDomain();
            var trustedProxyIps = InterServiceAuthConfigHelper.GetTrustedProxyIps();
            var resolvedIdentities = InterServiceAuthConfigHelper.GetAllowedIdentities(allowedIdentities);

            app.UseGrpcServerAuth(
                requireAuth: requireAuth,
                authMode: authMode,
                serviceMeshTrustDomain: trustDomain,
                trustedProxyIps: trustedProxyIps,
                allowedIdentities: resolvedIdentities,
                protectAllNonAnonymousEndpoints: true);
        }

        string appName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
        app.MapGet("/", () => appName).AllowAnonymous();
        return app;
    }

    /// <summary>
    /// Configures the full HTTP edge request pipeline (ForwardedHeaders, OWASP headers, CORS, Auth, RateLimiter, Controllers).
    /// </summary>
    public static WebApplication UseNpOnHttpEdge(
        this WebApplication app,
        Action<WebApplication>? configurePreAuth = null,
        EInterServiceIdentity[]? allowedIdentities = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(async (ctx, next) =>
        {
            if (ctx.Connection.RemoteIpAddress != null)
                ctx.Items[DefaultHeaderConstant.RawRemoteIpContextItemKey] = ctx.Connection.RemoteIpAddress;
            await next().ConfigureAwait(false);
        });

        app.UseForwardedHeaders();
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-XSS-Protection"] = "0";
            await next().ConfigureAwait(false);
        });

        app.UseRouting();

        if (EApplicationConfiguration.IsUseResponseCompression.GetAppSettingConfig().AsDefaultBool())
            app.UseResponseCompression();

        string corsPolicy = EApplicationConfiguration.CorsPolicy.GetAppSettingConfig().AsDefaultString();
        if (!string.IsNullOrWhiteSpace(corsPolicy))
        {
            app.UseCors(corsPolicy);
        }
        else if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
        {
            app.UseCors(builder => builder
                .AllowAnyOrigin()
                .AllowAnyMethod()
                .AllowAnyHeader()
                .WithExposedHeaders("X-Trace-Id", "X-Correlation-Id", "X-Request-Id", "traceparent"));
        }

        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
        if (authMode == EInterServiceAuthMode.Mtls)
            app.UseHttpsRedirection();

        configurePreAuth?.Invoke(app);

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            bool requireAuth = EApplicationConfiguration.InterServiceRequireAuth.GetAppSettingConfig().AsDefaultBool(true);
            string trustDomain = InterServiceAuthConfigHelper.GetServiceMeshTrustDomain();
            var trustedProxyIps = InterServiceAuthConfigHelper.GetTrustedProxyIps();
            var resolvedIdentities = InterServiceAuthConfigHelper.GetAllowedIdentities(allowedIdentities);

            app.UseGrpcServerAuth(
                requireAuth: requireAuth,
                authMode: authMode,
                serviceMeshTrustDomain: trustDomain,
                trustedProxyIps: trustedProxyIps,
                allowedIdentities: resolvedIdentities,
                protectAllNonAnonymousEndpoints: false);
        }

        app.MapControllers();

        string appName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
        app.MapGet("/", () => appName).AllowAnonymous();
        return app;
    }
}
