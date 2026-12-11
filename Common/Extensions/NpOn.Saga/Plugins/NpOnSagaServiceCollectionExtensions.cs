using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public interface ISagaPluginBuilder
{
    IServiceCollection Services { get; }
}

internal sealed class SagaPluginBuilder(IServiceCollection services) : ISagaPluginBuilder
{
    public IServiceCollection Services { get; } = services;
}

public sealed class SagaOutboxOptions
{
    public bool Enabled { get; set; } = true;
}

public sealed class RabbitMqResilienceOptions
{
    public int ConnectTimeoutMs { get; set; } = 1_500;
    public int TeardownTimeoutMs { get; set; } = 500;
    public string? ConnectionString { get; set; }
    public string? ExchangeName { get; set; }
}

public sealed class ClickHouseArchivalOptions
{
    public bool FailOpen { get; set; } = true;
    public string AuditTableName { get; set; } = "saga_entity_audit";
}

public static class NpOnSagaServiceCollectionExtensions
{
    public static ISagaPluginBuilder AddNpOnSaga(
        this IServiceCollection services,
        Action<NpOnSagaCoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var coreOptions = new NpOnSagaCoreOptions();
        configure?.Invoke(coreOptions);

        services.TryAddSingleton(coreOptions);
        services.TryAddSingleton<SagaOptimisticConcurrencyExecutor>();
        services.TryAddSingleton<ISagaRuntimeContext>(sp => new SagaRuntimeContext(
            executor: sp.GetRequiredService<SagaOptimisticConcurrencyExecutor>(),
            auditChannel: sp.GetService<SagaAuditChannel>(),
            loggerFactory: sp.GetService<ILoggerFactory>(),
            fieldPlugins: sp.GetServices<ISagaFieldPlugin>(),
            coreOptions: sp.GetRequiredService<NpOnSagaCoreOptions>(),
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>()));
        services.TryAddSingleton<ISagaRuntimeAccessor, SagaRuntimeAccessor>();

        return new SagaPluginBuilder(services);
    }

    public static ISagaPluginBuilder WithPostgreSqlOutbox(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new SagaOutboxOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        return builder;
    }

    public static ISagaPluginBuilder WithPostgreSqlInbox(
        this ISagaPluginBuilder builder,
        Action<SagaInboxOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new SagaInboxOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton<IPostgresSagaInboxStore>(sp => new PostgresSagaInboxStore(
            postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
            options: sp.GetRequiredService<SagaInboxOptions>(),
            logger: sp.GetService<ILogger<PostgresSagaInboxStore>>()));
        return builder;
    }

    public static ISagaPluginBuilder WithResilientRabbitMq(
        this ISagaPluginBuilder builder,
        Action<RabbitMqResilienceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new RabbitMqResilienceOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);

        // Coexists cleanly with AddRabbitMq() via TryAddSingleton
        builder.Services.TryAddSingleton<IRabbitMqConnection>(sp =>
        {
            string? connStr = options.ConnectionString;
            if (string.IsNullOrWhiteSpace(connStr))
                connStr = EApplicationConfiguration.RabbitMqConnection.GetAppSettingConfig().AsDefaultString();
            if (string.IsNullOrWhiteSpace(connStr))
                connStr = "amqp://guest:guest@localhost:5672/";

            string? exchange = options.ExchangeName;
            if (string.IsNullOrWhiteSpace(exchange))
                exchange = EApplicationConfiguration.RabbitMqExchangeName.GetAppSettingConfig().AsDefaultString();
            if (string.IsNullOrWhiteSpace(exchange))
                exchange = "npon.saga.events";

            return new RabbitMqConnection(connStr, exchange, sp.GetService<ILogger<RabbitMqConnection>>());
        });

        return builder;
    }

    public static ISagaPluginBuilder WithSagaOutboxRelay(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxRelayOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new SagaOutboxRelayOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(sp => new SagaOutboxRelayWorker(
            postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
            rabbitMqConnection: sp.GetService<IRabbitMqConnection>(),
            options: sp.GetRequiredService<SagaOutboxRelayOptions>(),
            logger: sp.GetService<ILogger<SagaOutboxRelayWorker>>(),
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SagaOutboxRelayWorker>());
        return builder;
    }

    public static ISagaPluginBuilder WithDeltaAudit(
        this ISagaPluginBuilder builder,
        Action<SagaAuditFlushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var coreOptions = builder.Services
            .Where(d => d.ServiceType == typeof(NpOnSagaCoreOptions) && d.ImplementationInstance is NpOnSagaCoreOptions)
            .Select(d => (NpOnSagaCoreOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        int capacity = coreOptions?.OutboxChannelCapacity ?? 50_000;
        builder.Services.TryAddSingleton(_ => new SagaAuditChannel(capacity));

        var flushOptions = builder.Services
            .Where(d => d.ServiceType == typeof(SagaAuditFlushOptions) && d.ImplementationInstance is SagaAuditFlushOptions)
            .Select(d => (SagaAuditFlushOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        if (flushOptions == null)
        {
            flushOptions = new SagaAuditFlushOptions();
            builder.Services.AddSingleton(flushOptions);
        }

        configure?.Invoke(flushOptions);

        builder.Services.TryAddSingleton(sp => new SagaAuditFlushWorker(
            auditChannel: sp.GetRequiredService<SagaAuditChannel>(),
            postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
            clickHouseFactory: sp.GetService<IClickHouseFactoryWrapper>(),
            options: sp.GetRequiredService<SagaAuditFlushOptions>(),
            logger: sp.GetService<ILogger<SagaAuditFlushWorker>>(),
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SagaAuditFlushWorker>());
        return builder;
    }

    public static ISagaPluginBuilder WithClickHouseAuditArchival(
        this ISagaPluginBuilder builder,
        Action<ClickHouseArchivalOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new ClickHouseArchivalOptions();
        configure?.Invoke(options);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(
            options.AuditTableName,
            nameof(ClickHouseArchivalOptions.AuditTableName));
        builder.Services.TryAddSingleton(options);

        var flushOptions = builder.Services
            .Where(d => d.ServiceType == typeof(SagaAuditFlushOptions) && d.ImplementationInstance is SagaAuditFlushOptions)
            .Select(d => (SagaAuditFlushOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        if (flushOptions != null)
        {
            flushOptions.EnableClickHouseArchival = true;
            flushOptions.ClickHouseFailOpen = options.FailOpen;
            flushOptions.ClickHouseAuditTableName = options.AuditTableName;
        }
        else
        {
            builder.Services.AddSingleton(new SagaAuditFlushOptions
            {
                EnableClickHouseArchival = true,
                ClickHouseFailOpen = options.FailOpen,
                ClickHouseAuditTableName = options.AuditTableName
            });
        }

        return builder;
    }

    public static ISagaPluginBuilder WithFieldPlugin<TPlugin>(this ISagaPluginBuilder builder)
        where TPlugin : class, ISagaFieldPlugin
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ISagaFieldPlugin, TPlugin>());
        return builder;
    }
}
