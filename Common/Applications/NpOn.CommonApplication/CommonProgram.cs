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
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.IdentityModel.Logging;
using NpOn.CommonGrpcCall;

namespace Common.Applications.NpOn.CommonApplication;

public abstract class CommonProgram
{
    public const string RateLimitPolicyAuthStrict = "auth-strict";
    public const string RateLimitPolicyApiDefault = "api-default";

    protected readonly string[] Args;
    private IWebHostEnvironment? _hostEnvironment;
    protected virtual bool UseControllers => true;
    protected virtual EInterServiceIdentity[] AllowedInterServiceIdentities => [];

    protected CommonProgram(string[] args)
    {
        Args = args;
    }

    protected async Task RunAsync()
    {
        var builder = CreateDefaultBuilder(Args);
        await builder.Services.AddCollectionServices(async (services) =>
        {
#pragma warning disable CS0618 // Type or member is obsolete
            ConfigureBaseServices(services);
#pragma warning restore CS0618 // Type or member is obsolete
            await ConfigureServices(services);

            // Add certificate rotation background service if mTLS mode is enabled
            var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
            var autoGenerate = EApplicationConfiguration.InterServiceAutoGenerateCertificates.GetAppSettingConfig()
                .AsDefaultBool(true);
            if (authMode == EInterServiceAuthMode.Mtls && autoGenerate)
            {
                var serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
                services.AddHostedService(sp => new CertificateRotationBackgroundService(
                    sp.GetRequiredService<ICertificateRotationService>(),
                    serviceName,
                    sp.GetRequiredService<ILogger<CertificateRotationBackgroundService>>()));
            }

            return services;
        });

        var app = builder.Build();

        await app.AddAppConfig(async (appConfig) =>
        {
            ConfigureBasePipeline(appConfig);
            await ConfigurePipeline(appConfig);
            return appConfig;
        });
        await app.RunAsync(); // run
    }


    #region For Enable Overrid Methods

    /// <summary>
    /// Configures services that are common to all applications.
    /// </summary>
    [Obsolete("Obsolete")]
    protected virtual void ConfigureBaseServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor(); // accessor

        services
            .UseDefaultForwardHeaderOptionMode() // forward header options /// Obsolete
            .UserLoggerDefaultMode() // logger
            .UseDefaultCompressMode(); // compress response

        services
            .UseDefaultKeyGenerationMode() // key generation
            .UseDefaultAuthorizationMode() // authorization
            .UseDefaultAuthenticationMode(); // authentication

        services.AddCors();

        if (UseControllers)
        {
            services.AddRateLimiter(ConfigureDefaultRateLimiter);
        }

#if DEBUG
        if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool()) // debug
            IdentityModelEventSource.ShowPII = true;
#endif

        // Register inter-service authentication services
        RegisterInterServiceAuthServices(services);
    }

    private void RegisterInterServiceAuthServices(IServiceCollection services)
    {
        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();

        if (authMode == EInterServiceAuthMode.Mtls)
        {
            var serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
            var storagePath = EApplicationConfiguration.InterServiceCertificateStoragePath.GetAppSettingConfig()
                .AsDefaultString("/certs");
            var clientCertPath = EApplicationConfiguration.InterServiceClientCertPath.GetAppSettingConfig()
                .AsDefaultString();
            var clientCertPassword = EApplicationConfiguration.InterServiceClientCertPassword.GetAppSettingConfig()
                .AsDefaultString();
            var serverCertPath = EApplicationConfiguration.InterServiceServerCertPath.GetAppSettingConfig()
                .AsDefaultString();
            var serverCertPassword = EApplicationConfiguration.InterServiceServerCertPassword.GetAppSettingConfig()
                .AsDefaultString();
            var caCertPath = EApplicationConfiguration.InterServiceCACertPath.GetAppSettingConfig()
                .AsDefaultString("/certs/ca.crt");
            var allowedIdentities = InterServiceAuthConfigHelper.GetAllowedIdentities(AllowedInterServiceIdentities);
            var sanHosts = InterServiceAuthConfigHelper.GetServerSanHosts();

            services.AddSingleton<IInterServiceCertificateService>(new InterServiceCertificateService(
                clientCertPath,
                clientCertPassword,
                serverCertPath,
                serverCertPassword,
                caCertPath,
                allowedIdentities: allowedIdentities));

            var autoGenerate = EApplicationConfiguration.InterServiceAutoGenerateCertificates.GetAppSettingConfig()
                .AsDefaultBool(true);
            if (autoGenerate)
            {
                var validityDays = EApplicationConfiguration.InterServiceCertificateValidityDays.GetAppSettingConfig()
                    .AsDefaultInt(90);
                var effectivePassword = !string.IsNullOrWhiteSpace(serverCertPassword)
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
            // Option 3B: Envoy sidecar handles mTLS/SPIFFE externally and forwards plaintext HTTP/2 (h2c) + XFCC
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        }

        // Register JWT token service (active in Jwt mode; retained in DI for backward-compatible GrpcHeaderConfig resolution)
        bool isDevelopment = _hostEnvironment?.IsDevelopment()
            ?? string.Equals(
                Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"),
                Environments.Development,
                StringComparison.OrdinalIgnoreCase);
        var interServiceSecret =
            EApplicationConfiguration.InterServiceSecretKey.GetAppSettingConfig().AsDefaultString();
        string resolvedSecret = ResolveAndValidateInterServiceSecret(isDevelopment, interServiceSecret);

        var tokenLifetimeMinutes = EApplicationConfiguration.InterServiceTokenLifetimeMinutes.GetAppSettingConfig()
            .AsDefaultInt();
        var keyRotationMinutes = EApplicationConfiguration.InterServiceKeyRotationMinutes.GetAppSettingConfig()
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

    /// <summary>
    /// Configures services specific to the derived application.
    /// </summary>
    protected abstract Task ConfigureServices(IServiceCollection services);

    /// <summary>
    /// Configures the common parts of the HTTP request pipeline.
    /// </summary>
    protected virtual void ConfigureBasePipeline(WebApplication app)
    {
        // Capture true TCP socket peer IP before ForwardedHeaders can rewrite Connection.RemoteIpAddress
        app.Use(async (ctx, next) =>
        {
            if (ctx.Connection.RemoteIpAddress != null)
                ctx.Items[DefaultHeaderConstant.RawRemoteIpContextItemKey] = ctx.Connection.RemoteIpAddress;
            await next();
        });

        // Apply ForwardedHeaders only on public Gateway/BFF nodes behind a trusted reverse proxy
        if (UseControllers)
        {
            app.UseForwardedHeaders();
        }

        // Security response headers (OWASP hardening)
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-XSS-Protection"] = "0";
            await next();
        });

        app.UseRouting();

        if (EApplicationConfiguration.IsUseResponseCompression.GetAppSettingConfig().AsDefaultBool())
            app.UseResponseCompression();

        // CORS middleware must be placed after UseRouting and before UseAuthentication/UseAuthorization
        // to correctly handle preflight OPTIONS requests.
        string corsPolicy = EApplicationConfiguration.CorsPolicy.GetAppSettingConfig().AsDefaultString();
        if (!string.IsNullOrWhiteSpace(corsPolicy))
        {
            app.UseCors(corsPolicy);
        }
        else if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
        {
            app.UseCors(builder => builder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
        }

        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
        if (authMode == EInterServiceAuthMode.Mtls)
        {
            app.UseHttpsRedirection();
        }

        app.UseAuthentication();
        app.UseAuthorization();

        if (UseControllers)
        {
            app.UseRateLimiter();
        }

        // Inter-service authentication middleware for gRPC (and strict all-endpoint protection for microservices)
        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            var requireAuth = EApplicationConfiguration.InterServiceRequireAuth.GetAppSettingConfig().AsDefaultBool(true);
            var trustDomain = InterServiceAuthConfigHelper.GetServiceMeshTrustDomain();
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
                    cancellationToken);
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

    /// <summary>
    /// Configures the HTTP request pipeline specific to the derived application (e.g., mapping gRPC services).
    /// </summary>
    protected abstract Task ConfigurePipeline(WebApplication app);

    #endregion For Enable Overrid Methods


    #region Private Methods

    private WebApplicationBuilder CreateDefaultBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        _hostEnvironment = builder.Environment;

        // add custom config (only new version) // appsettings.YAML
        builder.Configuration.Sources.Clear(); // clear appsettings.JSON
        builder.Configuration.AddYamlFile("appsettings.yaml", optional: true, reloadOnChange: true) // imperative
            .AddEnvironmentVariables() // override Docker Compose 
            // .AddYamlFile($"appsettings.{builder.Environment.EnvironmentName}.yaml", optional: true)
            ;

        builder.Configuration.InitConfigs(
            typeof(EApplicationConfiguration),
            typeof(EUrlConfiguration)
        );

        var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
        // host-domain-start
        string hostDomain = builder.Configuration.TryGetConfig(EApplicationConfiguration.HostDomain).AsDefaultString();
        var hostPort = builder.Configuration.TryGetConfig(EApplicationConfiguration.HostPort).AsDefaultInt();
        if (string.IsNullOrWhiteSpace(hostDomain))
            throw new Exception(EWebApplicationError.HostDomain.GetDisplayName());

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

    #endregion Private Methods
}