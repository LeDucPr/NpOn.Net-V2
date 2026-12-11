using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ClickHouseAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.KafkaAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonHttpApplication;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using MicroServices.Tracker.Service.NpOn.Tracker2WayService.Zero2Way.Handlers;
using MicroServices.Tracker.Service.NpOn.Tracker2WayService.Zero2Way.TriggersAndMessages.Triggers;
using MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.BroadcastHandlers;
using MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.TriggersAndMessages;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
using MicroServices.Tracker.StorageAdapter.NpOn.ITrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.GeneralProtoClient;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Account.V1;
using NpOn.Protos.General.V1;
using NpOn.Protos.Tracker.V1;

namespace MicroServices.Tracker.Service.NpOn.TrackerService;

public sealed class Program : HttpCommonProgram
{
    protected override bool UseControllers => false;
    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.Sso,
        EInterServiceIdentity.AccountService,
        EInterServiceIdentity.GeneralService,
        EInterServiceIdentity.TrackerService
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
        if (EApplicationConfiguration.IsUseGrpcStandardMode.GetAppSettingConfig().AsDefaultBool())
        {
            var serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
            services
                .AddDefaultKestrelListenConfig(out _)
                .AddGrpcDefaultMode()
                .AddScoped<GrpcHeaderConfig>(sp => new GrpcHeaderConfig(
                    EGrpcEndUseType.InternalServer,
                    null,
                    sp.GetRequiredService<IInterServiceTokenService>(),
                    serviceName))
                .AddProtoConnectService<FldMasterProtoService.FldMasterProtoServiceClient>(EUrlConfiguration.GeneralServiceUrl)
                .AddProtoConnectService(EUrlConfiguration.AccountServiceUrl, (s, url) =>
                {
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountInfoProtoService.AccountInfoProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AuthenticationProtoService.AuthenticationProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountPermissionProtoService.AccountPermissionProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountGroupProtoService.AccountGroupProtoServiceClient>(url);
                })
                .AddProtoConnectService<TrackerLogProtoService.TrackerLogProtoServiceClient>(EUrlConfiguration.TrackerServiceUrl);

            int grpcPort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
            if (grpcPort <= 0) grpcPort = 40003;
            int metricsPort = int.TryParse(Environment.GetEnvironmentVariable("MetricsPort"), out int parsedMetricsPort) && parsedMetricsPort > 0
                ? parsedMetricsPort
                : 40013;

            services.Configure<KestrelServerOptions>(options =>
            {
                options.ListenAnyIP(grpcPort, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http2;
                });
                options.ListenAnyIP(metricsPort, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http1;
                });
            });
        }

        IObjectPoolStore store = new ObjectPoolStore().PreAllocate(
            () => new NpOnWrapperResult(),
            100
        );
        services.AddSingleton<IObjectPoolStore>(_ => store);
        services.AddSingleton(store);

        if (EApplicationConfiguration.IsUseClickhouse.GetAppSettingConfig().AsDefaultBool())
            services.AddClickHouse(poolStore: store);

        if (EApplicationConfiguration.IsUseKafka.GetAppSettingConfig().AsDefaultBool())
            services.AddKafka();

        if (EApplicationConfiguration.IsUseRedisCache.GetAppSettingConfig().AsDefaultBool())
        {
            services
                .AddRedis()
                .AddSingleton<WarningBroadcastTrigger>()
                .AddRedisBroadcast(connectionString: null,
                    typeof(WarningBroadcastHandler)
                );
        }

        // zeroMq
        services
            .AddSingleton<TrackerLog2WayTrigger>()
            .AddZeroMqTwoWay(null, typeof(TrackerLog2WayHandler));

        // 3-partition fire-and-forget log ingestion pipeline
        services.AddSingleton<ITrackerLogIngestionQueue, TrackerLogPartitionedQueue>();
        services.AddSingleton<ITrackerLogBatchSink, ClickHouseKafkaTrackerLogSink>();
        services.AddHostedService<TrackerLogBatchWriterService>();

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        // GeneralService query resolution + L1 cache
        services.TryAddSingleton<ITrackerGeneralCommandCache, TrackerGeneralCommandL1Cache>();
        services.TryAddTransient<ITrackerGeneralCommandClient, TrackerGeneralProtoCommandClient>();

        // Add Service
        services.AddTransient<ITrackerLogService, TrackerLogService>();

        // Add StorageAdapter
        services.AddTransient<ISystemLogStorageAdapter, SystemLogStorageAdapter>();

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Add Map Grpc Service (Schema-First .proto + Code-First coexistence)
        app.MapGrpcService<TrackerLogProtoGrpcService>();
        app.MapGrpcService<TrackerLogService>();

        app.MapGet("/metrics", (ITrackerLogIngestionQueue queue) =>
                Results.Text(TrackerLogMetrics.Collect(queue), "text/plain; version=0.0.4"))
            .AllowAnonymous();

        app.MapGet("/metrics/json", (ITrackerLogIngestionQueue queue) =>
                Results.Json(TrackerLogMetrics.CollectJson(queue)))
            .AllowAnonymous();

        return Task.CompletedTask;
    }
}
