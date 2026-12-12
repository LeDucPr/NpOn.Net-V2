using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ClickHouseAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.KafkaAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;
using Common.Applications.NpOn.CommonApplication;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using MicroServices.Tracker.Service.NpOn.Tracker2WayService.Zero2Way.Handlers;
using MicroServices.Tracker.Service.NpOn.Tracker2WayService.Zero2Way.TriggersAndMessages.Triggers;
using MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.BroadcastHandlers;
using MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.TriggersAndMessages;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
using MicroServices.Tracker.StorageAdapter.NpOn.ITrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.QueryProtoClient;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using NpOn.CommonGrpcCall;
using ProtoBuf.Grpc.Server;

namespace MicroServices.Tracker.Service.NpOn.TrackerService;

/// <summary>
/// Composition Root for the <c>NpOn.TrackerService</c> telemetry and log-ingestion gRPC microservice.
/// </summary>
public sealed class Program : GrpcWorkerProgram
{
    private const int DefaultGrpcPort = 40003;
    private const int DefaultMetricsPort = 40013;
    private const int DefaultObjectPoolSize = 100;

    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.Sso,
        EInterServiceIdentity.AccountService,
        EInterServiceIdentity.QueryService,
        EInterServiceIdentity.TrackerService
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
                .AddConnectService(new TrackerQueryProtoClientResolver(), null, EUrlConfiguration.QueryServiceUrl)
                .AddConnectService(new AccountServiceClientResolver(), null, EUrlConfiguration.AccountServiceUrl);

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

        IObjectPoolStore poolStore = new ObjectPoolStore().PreAllocate(
            static () => new NpOnWrapperResult(),
            DefaultObjectPoolSize);

        var dataBuilder = services.AddNpOnData(opt => opt.ObjectPoolStore = poolStore);

        if (EApplicationConfiguration.IsUseClickhouse.GetAppSettingConfig().AsDefaultBool())
        {
            dataBuilder
                .AddClickHouse(poolStore: poolStore)
                .AddClickHouseReadReplicas(poolStore: poolStore);

            services.AddTransient<ISystemLogStorageAdapter>(sp => new SystemLogStorageAdapter(
                sp.GetRequiredService<IClickHouseFactoryWrapper>(),
                sp.GetRequiredService<ITrackerQueryCommandClient>()));
        }

        if (EApplicationConfiguration.IsUseRedisCache.GetAppSettingConfig().AsDefaultBool())
        {
            dataBuilder.AddRedis()
                .AddRedisBroadcast(
                    connectionString: null,
                    typeof(WarningBroadcastHandler),
                    typeof(TrackerQuerySyncBroadcastHandler));
            services
                .AddSingleton<WarningBroadcastTrigger>()
                .AddSingleton<QuerySyncBroadcastTrigger>();
        }

        var messagingBuilder = services.AddNpOnMessaging()
            .AddZeroMqTwoWay(null, typeof(TrackerLog2WayHandler));
        services.AddSingleton<TrackerLog2WayTrigger>();

        if (EApplicationConfiguration.IsUseKafka.GetAppSettingConfig().AsDefaultBool())
        {
            messagingBuilder.AddKafka();
        }

        // 3-partition fire-and-forget log ingestion pipeline
        services.AddSingleton<ITrackerLogIngestionQueue, TrackerLogPartitionedQueue>();
        services.AddSingleton<ITrackerLogBatchSink, ClickHouseKafkaTrackerLogSink>();
        services.AddHostedService<TrackerLogBatchWriterService>();

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        services.AddTransient<ITrackerLogService, TrackerLogService>();

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Eagerly resolve RedisBroadcastFactoryWrapper so Pub/Sub subscriptions activate immediately on boot.
        _ = app.Services.GetService<IRedisBroadcastFactoryWrapper>();

        app.MapGrpcService<TrackerLogService>();
        app.MapCodeFirstGrpcReflectionService();
        app.ExportStandaloneProtoFileOnDev(typeof(ITrackerLogService).Assembly);

        app.MapGet("/metrics", (ITrackerLogIngestionQueue queue) =>
                Results.Text(TrackerLogMetrics.Collect(queue), "text/plain; version=0.0.4"))
            .AllowAnonymous();

        app.MapGet("/metrics/json", (ITrackerLogIngestionQueue queue) =>
                Results.Json(TrackerLogMetrics.CollectJson(queue)))
            .AllowAnonymous();

        return Task.CompletedTask;
    }
}
