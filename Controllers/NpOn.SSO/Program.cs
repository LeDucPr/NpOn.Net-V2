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
using Controllers.NpOn.SSO.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Account.V1;

namespace Controllers.NpOn.SSO;

public sealed class Program : HttpCommonProgram
{
    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.AccountService,
        EInterServiceIdentity.GeneralService
    ];

    private Program(string[] args) : base(args)
    {
    }

    public static async Task Main(string[] args)
    {
        Program program = new Program(args);
        await program.RunAsync();
    }

    protected override Task ConfigureServices(IServiceCollection services)
    {
        HttpProtocols? protocols = null;
        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            var serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
            services
                .AddDefaultKestrelListenConfig(out protocols)
                .AddGrpcDefaultMode()
                .AddScoped<GrpcHeaderConfig>(sp => new GrpcHeaderConfig(
                    EGrpcEndUseType.InternalServer,
                    null,
                    sp.GetRequiredService<IInterServiceTokenService>(),
                    serviceName))
                .AddProtoConnectService(EUrlConfiguration.AccountServiceUrl, (s, url) =>
                {
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountInfoProtoService.AccountInfoProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AuthenticationProtoService.AuthenticationProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountPermissionProtoService.AccountPermissionProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountGroupProtoService.AccountGroupProtoServiceClient>(url);
                });
        }

        services.UseCorsDefaultMode() // cors
            .UseTokenValidatorDefaultMode() // valid custom logic for yours 
            .AddTrackerLogPipeline();

        int grpcHostPort = EApplicationConfiguration.PublicGrpcHostPort.GetAppSettingConfig().AsDefaultInt();
        if (grpcHostPort != 0 && protocols != null)
        {
            int basePort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
            HttpProtocols[] combineProtocols = [(HttpProtocols)protocols, HttpProtocols.Http1];
            var authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
            services.AddOptions<KestrelServerOptions>()
                .Configure<IServiceProvider>((options, sp) =>
                {
                    var certService = authMode == EInterServiceAuthMode.Mtls
                        ? sp.GetService<IInterServiceCertificateService>()
                        : null;

                    options.ListenAnyIP(basePort, // json (rest api) + optional internal grpc
                        listenOptions =>
                        {
                            listenOptions.Protocols = combineProtocols.CombineFlags();
                            if (authMode == EInterServiceAuthMode.Mtls && certService != null)
                            {
                                listenOptions.ApplyInterServiceMtls(certService, ClientCertificateMode.AllowCertificate);
                            }
                        });
                    options.ListenAnyIP(grpcHostPort,
                        listenOptions =>
                        {
                            listenOptions.Protocols = (HttpProtocols)protocols;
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

        services.AddControllers();
        services.AddControllers()
            .AddApplicationPart(typeof(HttpCommonProgram).Assembly); // NpOn.CommonRest(Api)Application

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        app.UseTrackerGatewayLogging();

        app.MapGrpcService<SsoAccountProtoGrpcService>();
        app.MapGrpcService<AccountController>();

        if (EApplicationConfiguration.IsUseMiddlewareLogger.GetAppSettingConfig().AsDefaultBool())
        {
            // app.UseRequestResponseLogging();
        }

        app.ExportStandaloneProtoFileOnDev(typeof(Program).Assembly);

        app.UseTokenValidation();
        app.UsePermissionValidation();
        app.MapTrackerClientMetrics();

        return Task.CompletedTask;
    }
}