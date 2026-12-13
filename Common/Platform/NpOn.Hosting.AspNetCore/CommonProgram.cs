using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using Common.Applications.NpOn.CommonApplication.Builders;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonApplication.Parameters;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Logging;
using NpOn.CommonGrpcCall;

namespace Common.Applications.NpOn.CommonApplication;

/// <summary>
/// Shared ASP.NET Core bootstrapper managing YAML + Environment configuration precedence,
/// inter-service auth (JWT/mTLS/ServiceMesh), Kestrel bindings, and pipeline orchestration.
/// </summary>
public abstract class CommonProgram
{
    public const string RateLimitPolicyAuthStrict = "auth-strict";
    public const string RateLimitPolicyApiDefault = "api-default";

    protected readonly string[] Args;
    private IWebHostEnvironment? _hostEnvironment;
    private IConfiguration? _configuration;

    protected virtual bool UseControllers => true;
    protected virtual EInterServiceIdentity[] AllowedInterServiceIdentities => [];

    protected CommonProgram(string[] args)
    {
        Args = args;
    }

    protected async Task RunAsync()
    {
        var app = await BuildHostAsync(Args).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Builds and configures the <see cref="WebApplication"/> host and request pipeline without starting Kestrel.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the host builder.</param>
    /// <returns>The configured <see cref="WebApplication"/> instance.</returns>
    protected internal WebApplication BuildHost(string[] args)
        => BuildHostAsync(args).GetAwaiter().GetResult();

    private async Task<WebApplication> BuildHostAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = CreateDefaultBuilder(args);
        await builder.Services.AddCollectionServices(async services =>
        {
#pragma warning disable CS0618
            ConfigureBaseServices(services);
#pragma warning restore CS0618
            await ConfigureServices(services).ConfigureAwait(false);

            var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
            bool autoGenerate = EApplicationConfiguration.InterServiceAutoGenerateCertificates.GetAppSettingConfig()
                .AsDefaultBool(true);
            if (authMode == EInterServiceAuthMode.Mtls && autoGenerate)
            {
                string serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
                services.AddHostedService(sp => new CertificateRotationBackgroundService(
                    sp.GetRequiredService<ICertificateRotationService>(),
                    serviceName,
                    sp.GetRequiredService<ILogger<CertificateRotationBackgroundService>>()));
            }

            return services;
        }).ConfigureAwait(false);

        var app = builder.Build();

        await app.AddAppConfig(async appConfig =>
        {
            ConfigureBasePipeline(appConfig);
            await ConfigurePipeline(appConfig).ConfigureAwait(false);
            return appConfig;
        }).ConfigureAwait(false);

        return app;
    }

    [Obsolete("Prefer GrpcWorkerProgram / HttpEdgeProgram or fluent AddNpOnGrpcWorker() / AddNpOnHttpEdge().")]
    protected virtual void ConfigureBaseServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddNpOnLogging(_configuration);

        if (UseControllers)
        {
            services
                .AddNpOnForwardedHeaders()
                .AddNpOnResponseCompression()
                .AddDefaultDataProtection()
                .AddNpOnEdgeAuthorization()
                .AddNpOnEdgeAuthentication();

            services.AddCors();
            services.AddRateLimiter(ConfigureDefaultRateLimiter);
        }

#if DEBUG
        if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            IdentityModelEventSource.ShowPII = true;
#endif

        RegisterInterServiceAuthServices(services);
    }

    private void RegisterInterServiceAuthServices(IServiceCollection services)
    {
        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();

        if (authMode == EInterServiceAuthMode.Mtls)
        {
            string serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
            string storagePath = EApplicationConfiguration.InterServiceCertificateStoragePath.GetAppSettingConfig()
                .AsDefaultString("/certs");
            string clientCertPath = EApplicationConfiguration.InterServiceClientCertPath.GetAppSettingConfig()
                .AsDefaultString();
            string clientCertPassword = EApplicationConfiguration.InterServiceClientCertPassword.GetAppSettingConfig()
                .AsDefaultString();
            string serverCertPath = EApplicationConfiguration.InterServiceServerCertPath.GetAppSettingConfig()
                .AsDefaultString();
            string serverCertPassword = EApplicationConfiguration.InterServiceServerCertPassword.GetAppSettingConfig()
                .AsDefaultString();
            string caCertPath = EApplicationConfiguration.InterServiceCACertPath.GetAppSettingConfig()
                .AsDefaultString("/certs/ca.crt");
            var allowedIdentities = InterServiceAuthConfigHelper.GetAllowedIdentities(AllowedInterServiceIdentities);
            var sanHosts = InterServiceAuthConfigHelper.GetServerSanHosts();

            services.AddSingleton<IInterServiceCertificateService>(sp => new InterServiceCertificateService(
                clientCertPath,
                clientCertPassword,
                serverCertPath,
                serverCertPassword,
                caCertPath,
                sp.GetService<ILogger<InterServiceCertificateService>>(),
                allowedIdentities));

            bool autoGenerate = EApplicationConfiguration.InterServiceAutoGenerateCertificates.GetAppSettingConfig()
                .AsDefaultBool(true);
            if (autoGenerate)
            {
                int validityDays = EApplicationConfiguration.InterServiceCertificateValidityDays.GetAppSettingConfig()
                    .AsDefaultInt(90);
                string effectivePassword = !string.IsNullOrWhiteSpace(serverCertPassword)
                    ? serverCertPassword
                    : clientCertPassword;

                services.AddSingleton<ICertificateGenerator>(sp => new CertificateGenerator(
                    sp.GetRequiredService<ILogger<CertificateGenerator>>(),
                    storagePath));

                services.AddSingleton<ICertificateRotationService>(sp => new CertificateRotationService(
                    sp.GetRequiredService<ICertificateGenerator>(),
                    sp.GetRequiredService<IInterServiceCertificateService>(),
                    sp.GetRequiredService<ILogger<CertificateRotationService>>(),
                    caCertPath,
                    validityDays,
                    clientCertPath: clientCertPath,
                    serverCertPath: serverCertPath,
                    certPassword: effectivePassword,
                    additionalDnsNames: sanHosts));
            }

            var clientCertMode = UseControllers
                ? ClientCertificateMode.AllowCertificate
                : ClientCertificateMode.RequireCertificate;
            services.ApplyInterServiceMtls(clientCertMode, serviceName);
        }
        else if (authMode == EInterServiceAuthMode.ServiceMesh)
        {
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        }

        bool isDevelopment = _configuration != null
            ? ProductionSecretGuard.ResolveIsDevEnvironment(_configuration, _hostEnvironment)
            : _hostEnvironment?.IsDevelopment()
              ?? string.Equals(
                  Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                  ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"),
                  Environments.Development,
                  StringComparison.OrdinalIgnoreCase);
        string interServiceSecret = (_configuration != null
                ? _configuration.ResolveConfigValue(EApplicationConfiguration.InterServiceSecretKey)
                : EApplicationConfiguration.InterServiceSecretKey.GetAppSettingConfig())
            .AsDefaultString();
        string resolvedSecret = ResolveAndValidateInterServiceSecret(isDevelopment, interServiceSecret);

        int tokenLifetimeMinutes = EApplicationConfiguration.InterServiceTokenLifetimeMinutes.GetAppSettingConfig()
            .AsDefaultInt();
        int keyRotationMinutes = EApplicationConfiguration.InterServiceKeyRotationMinutes.GetAppSettingConfig()
            .AsDefaultInt();
        services.AddSingleton<IInterServiceTokenService>(new InterServiceTokenService(
            resolvedSecret,
            tokenLifetimeMinutes > 0 ? TimeSpan.FromMinutes(tokenLifetimeMinutes) : TimeSpan.FromHours(1),
            keyRotationMinutes > 0 ? TimeSpan.FromMinutes(keyRotationMinutes) : TimeSpan.FromHours(6)));
    }

    public static string ResolveAndValidateInterServiceSecret(bool isDevelopment, string? interServiceSecret)
    {
        if (!isDevelopment &&
            (string.IsNullOrWhiteSpace(interServiceSecret) ||
             string.Equals(interServiceSecret.Trim(), InterServiceTokenService.DefaultDevPlaceholderSecret, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "InterServiceSecretKey must be explicitly configured with a non-default secret outside the Development environment.");
        }

        return string.IsNullOrWhiteSpace(interServiceSecret)
            ? InterServiceTokenService.DefaultDevPlaceholderSecret
            : interServiceSecret;
    }

    protected abstract Task ConfigureServices(IServiceCollection services);

    protected virtual void ConfigureBasePipeline(WebApplication app)
    {
        // Preserve raw socket peer IP before ForwardedHeaders rewrites RemoteIpAddress.
        app.Use(async (ctx, next) =>
        {
            if (ctx.Connection.RemoteIpAddress != null)
                ctx.Items[DefaultHeaderConstant.RawRemoteIpContextItemKey] = ctx.Connection.RemoteIpAddress;
            await next().ConfigureAwait(false);
        });

        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();

        if (UseControllers)
        {
            app.UseForwardedHeaders();

            // Security response headers (OWASP hardening) for HTTP edge traffic only.
            app.Use(async (ctx, next) =>
            {
                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                ctx.Response.Headers["X-Frame-Options"] = "DENY";
                ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
                ctx.Response.Headers["X-XSS-Protection"] = "0";
                await next().ConfigureAwait(false);
            });
        }

        app.UseRouting();

        if (UseControllers)
        {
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

            if (authMode == EInterServiceAuthMode.Mtls)
            {
                app.UseHttpsRedirection();
            }
        }

        ConfigurePreAuthPipeline(app);

        if (UseControllers)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();
        }

        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            bool requireAuth = EApplicationConfiguration.InterServiceRequireAuth.GetAppSettingConfig().AsDefaultBool(true);
            string trustDomain = InterServiceAuthConfigHelper.GetServiceMeshTrustDomain();
            var trustedProxyIps = InterServiceAuthConfigHelper.GetTrustedProxyIps();
            var allowedIdentities = InterServiceAuthConfigHelper.GetAllowedIdentities(AllowedInterServiceIdentities);
            app.UseGrpcServerAuth(
                requireAuth: requireAuth,
                authMode: authMode,
                serviceMeshTrustDomain: trustDomain,
                trustedProxyIps: trustedProxyIps,
                allowedIdentities: allowedIdentities,
                protectAllNonAnonymousEndpoints: !UseControllers);
        }

        if (UseControllers)
        {
            app.MapControllers();
        }

        string appName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
        app.MapGet("/", () => appName).AllowAnonymous();
    }

    /// <summary>
    /// Configures ASP.NET Core Rate Limiting with strict auth throttling and default API token-bucket limits.
    /// </summary>
    public static void ConfigureDefaultRateLimiter(RateLimiterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            int retryAfterSeconds = 60;
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            }

            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.HttpContext.Response.Headers["Retry-After"] =
                retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

            if (!context.HttpContext.Response.HasStarted)
            {
                context.HttpContext.Response.ContentType = "application/json";
                await context.HttpContext.Response.WriteAsync(
                    $"{{\"status\":false,\"error\":\"Too many requests. Please retry after {retryAfterSeconds} seconds.\"}}",
                    cancellationToken).ConfigureAwait(false);
            }
        };

        options.AddPolicy(RateLimitPolicyAuthStrict, httpContext =>
        {
            string partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
        });

        options.AddPolicy(RateLimitPolicyApiDefault, httpContext =>
        {
            string? userId = httpContext.User?.FindFirst(JwtRegisteredClaimNames.Sid)?.Value
                             ?? httpContext.User?.Identity?.Name;
            string partitionKey = !string.IsNullOrWhiteSpace(userId)
                ? $"user:{userId}"
                : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

            return RateLimitPartition.GetTokenBucketLimiter(partitionKey, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = 120,
                ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                TokensPerPeriod = 120,
                AutoReplenishment = true,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
        });
    }

    protected virtual void ConfigurePreAuthPipeline(WebApplication app) { }

    protected abstract Task ConfigurePipeline(WebApplication app);

    private WebApplicationBuilder CreateDefaultBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        _hostEnvironment = builder.Environment;
        _configuration = builder.Configuration;

        // YAML base config with EnvironmentVariables precedence override for containers/Kubernetes.
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddYamlFile("appsettings.yaml", optional: true, reloadOnChange: true)
            .AddEnvironmentVariables();

        builder.Configuration.InitConfigs(
            typeof(EApplicationConfiguration),
            typeof(EUrlConfiguration));

        string? appName = builder.Configuration.ResolveConfigValue(EApplicationConfiguration.AppName);
        bool requireJwtSigningKey = UseControllers ||
                                    string.Equals(appName?.Trim(), "AccountService", StringComparison.OrdinalIgnoreCase);
        ProductionSecretGuard.ValidateOrThrow(builder.Configuration, builder.Environment, requireJwtSigningKey);

        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
        string hostDomain = builder.Configuration.TryGetConfig(EApplicationConfiguration.HostDomain).AsDefaultString();
        int hostPort = builder.Configuration.TryGetConfig(EApplicationConfiguration.HostPort).AsDefaultInt();
        if (string.IsNullOrWhiteSpace(hostDomain))
            throw new InvalidOperationException(EWebApplicationError.HostDomain.GetDisplayName());

        hostDomain = hostDomain.Trim().TrimEnd('/');
        if (authMode == EInterServiceAuthMode.Mtls &&
            hostDomain.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            hostDomain = $"https://{hostDomain["http://".Length..]}";
        }
        else if (authMode != EInterServiceAuthMode.Mtls &&
                 hostDomain.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            hostDomain = $"http://{hostDomain["https://".Length..]}";
        }

        bool hasExplicitPort = Uri.TryCreate(hostDomain, UriKind.Absolute, out var parsedUri) && !parsedUri.IsDefaultPort;
        string listenUrl = hostPort > 0 && !hasExplicitPort ? $"{hostDomain}:{hostPort}" : hostDomain;
        builder.WebHost.UseUrls(listenUrl);
        return builder;
    }
}
