using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.KafkaAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RabbitMqAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;
using Common.Applications.NpOn.CommonApplication;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using Common.Infrastructures.NpOn.PostgresExtCm.Results;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Service.NpOn.AccountService.KafkaConsumers;
using MicroServices.Account.Service.NpOn.AccountService.RabbitMqConsumers;
using MicroServices.Account.Service.NpOn.AccountService.RedisBroadcast;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using NpOn.CommonGrpcCall;
using ProtoBuf.Grpc.Server;

namespace MicroServices.Account.Service.NpOn.AccountService;

/// <summary>
/// Composition Root for the <c>NpOn.AccountService</c> gRPC microservice.
/// </summary>
public sealed class Program : GrpcWorkerProgram
{
    private const int DefaultGrpcPort = 40004;
    private const int DefaultMetricsPort = 40104;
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
                .AddConnectService(new QueryProtoClientResolver(), null, EUrlConfiguration.QueryServiceUrl)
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

        IObjectPoolStore poolStore = new ObjectPoolStore().PreAllocate(
            static () => new PostgresResultSetWrapper(),
            DefaultObjectPoolSize);

        services.AddNpOnData(opt => opt.ObjectPoolStore = poolStore)
            .AddPostgres(poolStore: poolStore)
            .AddPostgresReadReplicas(poolStore: poolStore)
            .AddRedis()
            .AddRedisBroadcast(connectionString: null, typeof(QuerySyncBroadcastHandler));
        services.AddSingleton<QuerySyncBroadcastTrigger>();

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        var messagingBuilder = services.AddNpOnMessaging()
            .AddZeroMqTwoWay(connectionString: null)
            .AddZeroMqMultiClients([EUrlConfiguration.TrackerServiceUrl]);

        bool isUseRabbitMq = EApplicationConfiguration.IsUseRabbitMq.GetAppSettingConfig().AsDefaultBool();
        if (isUseRabbitMq)
        {
            messagingBuilder.AddRabbitMq();
            services.AddSingleton<AccountSaveLoginRabbitMqConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLoginRabbitMqConsumer>>();
            services.AddSingleton<AccountSaveLogoutRabbitMqConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLogoutRabbitMqConsumer>>();
        }

        bool isUseKafka = EApplicationConfiguration.IsUseKafka.GetAppSettingConfig().AsDefaultBool();
        if (isUseKafka)
        {
            messagingBuilder.AddKafka();
            services.AddTransient<AccountSaveLoginKafkaConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLoginKafkaConsumer>>();
        }

        services.AddNpOnTracker();

        services.AddNpOnSaga(opt => opt.DefaultMaxOccRetries = 3)
            .UsePostgresOutbox()
            .UsePostgresInbox(opt => opt.MaxRetryBeforeDeadLetter = 3)
            .UseResilientRabbitMq(opt => opt.TeardownTimeoutMs = 500)
            .UseRabbitMqOutboxRelay(opt =>
            {
                opt.Enabled = isUseRabbitMq;
                opt.ExchangeName = "NpOn.AccountService.Saga";
                opt.DeadLetterExchangeName = "NpOn.AccountService.Saga.DLX";
                opt.DeadLetterQueueName = "NpOn.AccountService.Saga.DLQ";
                opt.DeadLetterRoutingKey = "NpOn.AccountService.Saga.DLQ";
                opt.PollIntervalMs = 200;
                opt.StaleProcessingRecoverySeconds = 120;
                opt.RegisterTypedEvent<AccountSaveLoginEvent>();
                opt.RegisterTypedEvent<AccountSaveLogoutEvent>();
            })
            .UsePostgresDeltaAudit(opt => opt.FlushIntervalMs = 50);

        services.AddTransient<IAccountInfoService, AccountInfoService>();
        services.AddTransient<IAuthenticationService, AuthenticationService>();
        services.AddTransient<IAccountPermissionService, AccountPermissionService>();
        services.AddTransient<IAccountPermissionInternalService, AccountPermissionService>();
        services.AddTransient<IAccountGroupService, AccountGroupService>();

        services.AddTransient<IAccountInfoStorageAdapter, AccountInfoStorageAdapter>();
        services.AddTransient<IAccountPermissionStorageAdapter, AccountPermissionStorageAdapter>();
        services.AddTransient<IAuthenticationStorageAdapter, AuthenticationStorageAdapter>();
        services.AddTransient<IAccountTokenAndPermissionRedisRepository, AccountTokenAndPermissionRedisRepository>();
        services.AddTransient<IAccountGroupStorageAdapter, AccountGroupStorageAdapter>();
        services.AddTransient<IAccountDbQueryExecutor, AccountDbQueryExecutor>();

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Eagerly resolve RedisBroadcastFactoryWrapper so Pub/Sub subscriptions activate immediately on boot.
        _ = app.Services.GetService<IRedisBroadcastFactoryWrapper>();

        app.MapGrpcService<AccountInfoService>();
        app.MapGrpcService<AuthenticationService>();
        app.MapGrpcService<AccountPermissionService>();
        app.MapGrpcService<AccountGroupService>();
        app.MapCodeFirstGrpcReflectionService();
        app.ExportStandaloneProtoFileOnDev(typeof(IAuthenticationService).Assembly);
        app.MapTrackerClientMetrics();

        return Task.CompletedTask;
    }
}
