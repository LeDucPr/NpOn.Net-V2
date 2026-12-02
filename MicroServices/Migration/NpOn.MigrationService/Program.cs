using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.CassandraAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.RabbitMqAppExtUse;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonHttpApplication;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using MicroServices.Migration.Service.NpOn.IMigrationService;
using MicroServices.Migration.Service.NpOn.MigrationService.Services;
using Microsoft.AspNetCore.Builder;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Migration.V1;

namespace MicroServices.Migration.Service.NpOn.MigrationService;

public sealed class Program : HttpCommonProgram
{
    protected override bool UseControllers => false;
    protected override EInterServiceIdentity[] AllowedInterServiceIdentities =>
    [
        EInterServiceIdentity.Sso,
        EInterServiceIdentity.MigrationService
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
                .AddProtoConnectService<CassandraMigrationProtoService.CassandraMigrationProtoServiceClient>(EUrlConfiguration.MigrationService);
        }
        // .AddConnectService(new GeneralServiceClientResolver(), null, EUrlConfiguration.GeneralServiceUrl)
        // .AddConnectService(new AccountServiceClientResolver(), null, EUrlConfiguration.AccountServiceUrl);

        // Register ObjectPoolStore and pre-allocate PostgresResultSetWrapper
        IObjectPoolStore store = new ObjectPoolStore().PreAllocate(
            () => new NpOnWrapperResult(),
            1000
        );
        services.AddSingleton(store);
        services
            .AddCassandra(poolStore: store)
            .AddPostgres(poolStore: store);

        // .AddRedis();


        // Add Service
        // services.AddTransient<CassandraMigration>();
        // services.AddTransient<ICassandraMigration>(sp => sp.GetRequiredService<CassandraMigration>());
        services.AddTransient<CassandraMigration, CassandraMigration>();


        if (EApplicationConfiguration.IsStartAsync.GetAppSettingConfig().AsDefaultBool())
        {
            services.AddHostedService<HostingApp>();
        }

        // rabbitMq
        bool isUseRabbitMq = EApplicationConfiguration.IsUseRabbitMq.GetAppSettingConfig().AsDefaultBool();
        if (isUseRabbitMq)
        {
            services.AddRabbitMq(); // rabbitMq
            // services.AddTransient<AccountSaveLoginRabbitMqConsumer>()
            //     .AddHostedService<ConsumerHostedService<AccountSaveLoginRabbitMqConsumer>>();
            // services.AddTransient<AccountSaveLogoutRabbitMqConsumer>()
            //     .AddHostedService<ConsumerHostedService<AccountSaveLogoutRabbitMqConsumer>>();
        }

        // kafka
        // bool isUseKafka = EApplicationConfiguration.IsUseKafka.GetAppSettingConfig().AsDefaultBool();
        // if (isUseKafka)
        // {
        //     services.AddKafka(); // kafka
        //     services.AddTransient<AccountSaveLoginKafkaConsumer>()
        //         .AddHostedService<ConsumerHostedService<AccountSaveLoginKafkaConsumer>>();
        // }


        // Add Repository
        // services.AddTransient<IAccountInfoStorageAdapter, AccountInfoStorageAdapter>();

        return Task.CompletedTask;
    }

    // protected override void ConfigureBasePipeline(WebApplication app)
    // { app.MapGet("/", () => "NpOn.AccountService"); base.ConfigureBasePipeline(app); }

    protected override Task ConfigurePipeline(WebApplication app)
    {
        // Add Map Grpc Service (Schema-First .proto + Code-First coexistence)
        app.MapGrpcService<CassandraMigrationProtoGrpcService>();
        app.MapGrpcService<CassandraMigration>();
        return Task.CompletedTask;
    }
}