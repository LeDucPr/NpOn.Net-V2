using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.NpOn.CommonApplication;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Query.Service.NpOn.QueryService.Services;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using NpOn.CommonGrpcCall;
using ProtoBuf.Grpc.Server;

namespace MicroServices.Query.Service.NpOn.QueryService;

/// <summary>
/// Composition Root for the <c>NpOn.QueryService</c> Central Query Master gRPC microservice.
/// </summary>
public sealed class Program : GrpcWorkerProgram
{
    private const int DefaultGrpcPort = 40000;
    private const int DefaultMetricsPort = 40100;
    private const int DefaultObjectPoolSize = 100;

    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.Sso,
        EInterServiceIdentity.AccountService,
        EInterServiceIdentity.QueryService,
        EInterServiceIdentity.TrackerService,
        EInterServiceIdentity.QueryDeployCli
    ];

    private Program(string[] args) : base(args)
    {
    }

    public static async Task Main(string[] args)
    {
        var program = new Program(args);
        await program.RunAsync();
    }

    protected override Task ConfigureServices(IServiceCollection services)
    {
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
                .AddConnectService(new QueryServiceClientResolver(), null, EUrlConfiguration.QueryServiceUrl)
                .AddConnectService(new TrackerServiceClientResolver(), null, EUrlConfiguration.TrackerServiceUrl);

            int grpcPort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
            if (grpcPort <= 0)
            {
                grpcPort = DefaultGrpcPort;
            }

            int metricsPort = int.TryParse(Environment.GetEnvironmentVariable("MetricsPort"), out int parsedMetricsPort) &&
                              parsedMetricsPort > 0
                ? parsedMetricsPort
                : DefaultMetricsPort;

            services.Configure<KestrelServerOptions>(options =>
            {
                options.ListenAnyIP(grpcPort, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
                options.ListenAnyIP(metricsPort, listenOptions => listenOptions.Protocols = HttpProtocols.Http1);
            });
        }

        int configuredPoolSize = EApplicationConfiguration.PostgresConnectionNumber.GetAppSettingConfig().AsDefaultInt();
        int safePoolSize = configuredPoolSize > 0 ? configuredPoolSize : DefaultObjectPoolSize;

        IObjectPoolStore poolStore = new ObjectPoolStore().PreAllocate(
            static () => new NpOnWrapperResult(),
            safePoolSize);

        var dataBuilder = services.AddNpOnData(opt => opt.ObjectPoolStore = poolStore)
            .AddPostgres(poolStore: poolStore)
            .AddPostgresReadReplicas(poolStore: poolStore);

        if (EApplicationConfiguration.IsUseRedisCache.GetAppSettingConfig().AsDefaultBool())
        {
            dataBuilder.AddRedis().AddRedisBroadcast();
        }

        services.AddSingleton<IWrapperCacheStore<string, List<TblFldRModel>>>(_ =>
            new WrapperCacheStore<string, List<TblFldRModel>>());

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        services.AddNpOnTracker();
        services.AddTransient<IFldMasterService, FldMasterService>();

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Eagerly resolve RedisBroadcastFactoryWrapper so publisher multiplexer connects at startup.
        _ = app.Services.GetService<IRedisBroadcastFactoryWrapper>();

        app.MapGrpcService<FldMasterService>();
        app.MapCodeFirstGrpcReflectionService();
        app.ExportStandaloneProtoFileOnDev(typeof(IFldMasterService).Assembly);
        app.MapTrackerClientMetrics();

        return Task.CompletedTask;
    }
}
