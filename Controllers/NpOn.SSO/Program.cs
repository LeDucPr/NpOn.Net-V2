using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Middlewares;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonHttpApplication;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Controllers.NpOn.SSO.Controllers;
using Controllers.NpOn.SSO.Security;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using NpOn.CommonGrpcCall;

namespace Controllers.NpOn.SSO;

/// <summary>
/// Composition Root for the <c>NpOn.SSO</c> HTTP Edge &amp; Public gRPC Gateway.
/// </summary>
public sealed class Program : HttpEdgeProgram
{
    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.AccountService,
        EInterServiceIdentity.QueryService
    ];

    private Program(string[] args) : base(args)
    {
    }

    public static async Task Main(string[] args)
    {
        var program = new Program(args);
        await program.RunAsync();
    }

    protected override async Task ConfigureServices(IServiceCollection services)
    {
        // Registers MVC controllers once with GuidEmptyAsNullConverter + WhenWritingNull JSON options.
        await base.ConfigureServices(services).ConfigureAwait(false);

        HttpProtocols? configuredProtocols = EApplicationConfiguration.KestrelServerOptions
            .GetAppSettingConfig()
            .AsEmptyString()
            .ToEnum<HttpProtocols>();

        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            string serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
            services.AddNpOnKestrel()
                .AddNpOnGrpc();

            services
                .AddScoped<GrpcHeaderConfig>(sp => new GrpcHeaderConfig(
                    EGrpcEndUseType.InternalServer,
                    null,
                    sp.GetRequiredService<IInterServiceTokenService>(),
                    serviceName))
                .AddConnectService(
                    new AccountServiceClientResolver(),
                    eUrlConfiguration: EUrlConfiguration.AccountServiceUrl)
                .AddConnectService(
                    new TrackerServiceClientResolver(),
                    eUrlConfiguration: EUrlConfiguration.TrackerServiceUrl);
        }

        services.AddNpOnCors()
            .AddNpOnJwtSecurity()
            .AddSessionClient<AccountGrpcSessionClient>()
            .AddPermissionSyncClient<AccountGrpcPermissionSyncClient>();
        services.AddNpOnTracker();

        int grpcHostPort = EApplicationConfiguration.PublicGrpcHostPort.GetAppSettingConfig().AsDefaultInt();
        if (grpcHostPort != 0 && configuredProtocols.HasValue)
        {
            int basePort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
            HttpProtocols[] combinedProtocols = [configuredProtocols.Value, HttpProtocols.Http1];
            var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();

            services.AddOptions<KestrelServerOptions>()
                .Configure<IServiceProvider>((options, sp) =>
                {
                    var certService = authMode == EInterServiceAuthMode.Mtls
                        ? sp.GetService<IInterServiceCertificateService>()
                        : null;

                    options.ListenAnyIP(basePort, listenOptions =>
                    {
                        listenOptions.Protocols = combinedProtocols.CombineFlags();
                        if (authMode == EInterServiceAuthMode.Mtls && certService != null)
                        {
                            listenOptions.ApplyInterServiceMtls(certService, ClientCertificateMode.AllowCertificate);
                        }
                    });

                    options.ListenAnyIP(grpcHostPort, listenOptions =>
                    {
                        listenOptions.Protocols = configuredProtocols.Value;
                        if (authMode == EInterServiceAuthMode.Mtls && certService != null)
                        {
                            listenOptions.ApplyInterServiceMtls(certService, ClientCertificateMode.RequireCertificate);
                        }
                    });
                });
        }

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }
    }

    protected override void ConfigurePreAuthPipeline(WebApplication app)
    {
        app.UseTrackerGatewayLogging();
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        app.MapGrpcService<AccountController>();

        app.ExportStandaloneProtoFileOnDev(typeof(Program).Assembly);

        app.UseTokenValidation();
        app.UsePermissionValidation();
        app.MapTrackerClientMetrics();

        return Task.CompletedTask;
    }
}
