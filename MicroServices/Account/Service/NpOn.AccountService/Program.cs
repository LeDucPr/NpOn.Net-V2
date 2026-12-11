using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.KafkaAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RabbitMqAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RedisAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Applications.NpOn.CommonHttpApplication;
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
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.GeneralProtoClient;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Account.V1;
using NpOn.Protos.Tracker.V1;

namespace MicroServices.Account.Service.NpOn.AccountService;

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
                .AddConnectService(new GeneralProtoClientResolver(), null, EUrlConfiguration.GeneralServiceUrl)
                .AddProtoConnectService<TrackerLogProtoService.TrackerLogProtoServiceClient>(EUrlConfiguration.TrackerServiceUrl)
                .AddProtoConnectService(EUrlConfiguration.AccountServiceUrl, (s, url) =>
                {
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountInfoProtoService.AccountInfoProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AuthenticationProtoService.AuthenticationProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountPermissionProtoService.AccountPermissionProtoServiceClient>(url);
                    s.RegisterSchemaFirstGrpcClientLoadBalancing<AccountGroupProtoService.AccountGroupProtoServiceClient>(url);
                });

            int grpcPort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
            if (grpcPort <= 0) grpcPort = 40004;
            int metricsPort = int.TryParse(Environment.GetEnvironmentVariable("MetricsPort"), out int parsedMetricsPort) && parsedMetricsPort > 0
                ? parsedMetricsPort
                : 40104;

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

        // Register ObjectPoolStore and pre-allocate PostgresResultSetWrapper
        IObjectPoolStore store = new ObjectPoolStore().PreAllocate(
            () => new PostgresResultSetWrapper(),
            100
        );
        services.AddSingleton<IObjectPoolStore>(_ => store);
        services.AddSingleton(store);
        services
            .AddPostgres(poolStore: store)
            .AddRedis()
            .AddSingleton<GeneralQuerySyncBroadcastTrigger>()
            .AddRedisBroadcast(connectionString: null, typeof(GeneralQuerySyncBroadcastHandler));

        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        // rabbitMq & NpOn.Saga Plugin Core (Outbox + Inbox + Delta Audit)
        bool isUseRabbitMq = EApplicationConfiguration.IsUseRabbitMq.GetAppSettingConfig().AsDefaultBool();
        if (isUseRabbitMq)
        {
            services.AddRabbitMq(); // rabbitMq
            services.AddSingleton<AccountSaveLoginRabbitMqConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLoginRabbitMqConsumer>>();
            services.AddSingleton<AccountSaveLogoutRabbitMqConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLogoutRabbitMqConsumer>>();
        }

        services.AddTrackerLogPipeline();

        services.AddNpOnSaga(opt => opt.DefaultMaxOccRetries = 3)
            .WithPostgreSqlOutbox()
            .WithPostgreSqlInbox(opt => opt.MaxRetryBeforeDeadLetter = 3)
            .WithResilientRabbitMq(opt => opt.TeardownTimeoutMs = 500)
            .WithSagaOutboxRelay(opt =>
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
            .WithDeltaAudit(opt => opt.FlushIntervalMs = 50);

        // kafka
        bool isUseKafka = EApplicationConfiguration.IsUseKafka.GetAppSettingConfig().AsDefaultBool();
        if (isUseKafka)
        {
            services.AddKafka(); // kafka
            services.AddTransient<AccountSaveLoginKafkaConsumer>()
                .AddHostedService<ConsumerHostedService<AccountSaveLoginKafkaConsumer>>();
        }

        // zeromq 
        services.AddZeroMqTwoWay(connectionString: null);
        services.AddZeroMqMultiClients([
                EUrlConfiguration.TrackerServiceUrl
            ]
            /*, handler*/);

        // Add Service
        services.AddTransient<IAccountInfoService, AccountInfoService>();
        services.AddTransient<IAuthenticationService, AuthenticationService>();
        services.AddTransient<IAccountPermissionService, AccountPermissionService>();
        services.AddTransient<IAccountGroupService, AccountGroupService>();

        // Add Repository
        services.AddTransient<IAccountInfoStorageAdapter, AccountInfoStorageAdapter>();
        services.AddTransient<IAccountPermissionStorageAdapter, AccountPermissionStorageAdapter>();
        services.AddTransient<IAuthenticationStorageAdapter, AuthenticationStorageAdapter>();
        services.AddTransient<IAccountTokenAndPermissionRedisRepository, AccountTokenAndPermissionRedisRepository>();
        services.AddTransient<IAccountGroupStorageAdapter, AccountGroupStorageAdapter>();

        return Task.CompletedTask;
    }

    // protected override void ConfigureBasePipeline(WebApplication app)
    // { app.MapGet("/", () => "NpOn.AccountService"); base.ConfigureBasePipeline(app); }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Eagerly resolve RedisBroadcastFactoryWrapper so Pub/Sub subscriptions activate immediately on boot.
        _ = app.Services.GetService<IRedisBroadcastFactoryWrapper>();

        // Add Map Grpc Service (Schema-First .proto + Code-First coexistence)
        app.MapGrpcService<AccountInfoProtoGrpcService>();
        app.MapGrpcService<AuthenticationProtoGrpcService>();
        app.MapGrpcService<AccountPermissionProtoGrpcService>();
        app.MapGrpcService<AccountGroupProtoGrpcService>();
        app.MapGrpcService<AccountInfoService>();
        app.MapGrpcService<AuthenticationService>();
        app.MapGrpcService<AccountPermissionService>();
        app.MapGrpcService<AccountGroupService>();
        app.MapTrackerClientMetrics();
        return Task.CompletedTask;
    }
}