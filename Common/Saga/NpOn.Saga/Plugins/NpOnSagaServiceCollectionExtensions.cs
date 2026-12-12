using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Fluent DI builder returned by <see cref="NpOnSagaServiceCollectionExtensions.AddNpOnSaga"/>.
/// </summary>
public interface ISagaPluginBuilder
{
    IServiceCollection Services { get; }
}

internal sealed class SagaPluginBuilder(IServiceCollection services) : ISagaPluginBuilder
{
    public IServiceCollection Services { get; } = services;
}

/// <summary>
/// Core DI registration entry points for <c>NpOn.Saga</c>.
/// Provider-specific extensions (<c>UsePostgresOutbox</c>, <c>UseClickHouseBinaryAudit</c>, <c>UseResilientRabbitMq</c>)
/// live in <c>NpOn.Saga.Postgres</c>, <c>NpOn.Saga.ClickHouse</c>, and <c>NpOn.Saga.RabbitMq</c>.
/// </summary>
public static class NpOnSagaServiceCollectionExtensions
{
    /// <summary>
    /// Registers core Saga OCC, runtime context, and fluent plugin infrastructure.
    /// </summary>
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
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>(),
            postgresMergeStrategy: sp.GetService<ISagaPostgresMergeStrategy>()));
        services.TryAddSingleton<ISagaRuntimeAccessor, SagaRuntimeAccessor>();

        return new SagaPluginBuilder(services);
    }

    /// <summary>
    /// Registers a custom <see cref="ISagaFieldPlugin"/> transformer for Audit and Outbox delta payloads.
    /// </summary>
    public static ISagaPluginBuilder WithFieldPlugin<TPlugin>(this ISagaPluginBuilder builder)
        where TPlugin : class, ISagaFieldPlugin
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ISagaFieldPlugin, TPlugin>());
        return builder;
    }

    /// <summary>
    /// Shared idempotent registration helper used by audit sink packages (<c>NpOn.Saga.Postgres</c>, <c>NpOn.Saga.ClickHouse</c>)
    /// to wire <see cref="SagaAuditChannel"/>, <see cref="SagaAuditFlushOptions"/>, and <see cref="SagaAuditFlushWorker"/> once.
    /// </summary>
    public static SagaAuditFlushOptions EnsureAuditFlushWorkerRegistered(
        this ISagaPluginBuilder builder,
        Action<SagaAuditFlushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var coreOptions = builder.Services
            .Where(static d => d.ServiceType == typeof(NpOnSagaCoreOptions) && d.ImplementationInstance is NpOnSagaCoreOptions)
            .Select(static d => (NpOnSagaCoreOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        int capacity = coreOptions?.OutboxChannelCapacity ?? 50_000;
        builder.Services.TryAddSingleton(_ => new SagaAuditChannel(capacity));

        var flushOptions = builder.Services
            .Where(static d => d.ServiceType == typeof(SagaAuditFlushOptions) && d.ImplementationInstance is SagaAuditFlushOptions)
            .Select(static d => (SagaAuditFlushOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        if (flushOptions == null)
        {
            flushOptions = new SagaAuditFlushOptions();
            builder.Services.AddSingleton(flushOptions);
        }

        configure?.Invoke(flushOptions);

        builder.Services.TryAddSingleton(sp => new SagaAuditFlushWorker(
            auditChannel: sp.GetRequiredService<SagaAuditChannel>(),
            sinks: sp.GetServices<ISagaAuditSink>(),
            options: sp.GetRequiredService<SagaAuditFlushOptions>(),
            logger: sp.GetService<ILogger<SagaAuditFlushWorker>>(),
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>()));

        if (!IsHostedServiceRegistered<SagaAuditFlushWorker>(builder.Services))
        {
            builder.Services.AddHostedService(static sp => sp.GetRequiredService<SagaAuditFlushWorker>());
        }

        return flushOptions;
    }

    /// <summary>
    /// Shared idempotent registration helper for <see cref="SagaOutboxRelayWorker"/>.
    /// </summary>
    public static SagaOutboxRelayOptions EnsureOutboxRelayWorkerRegistered(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxRelayOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = builder.Services
            .Where(static d => d.ServiceType == typeof(SagaOutboxRelayOptions) && d.ImplementationInstance is SagaOutboxRelayOptions)
            .Select(static d => (SagaOutboxRelayOptions)d.ImplementationInstance!)
            .FirstOrDefault();

        if (options == null)
        {
            options = new SagaOutboxRelayOptions();
            builder.Services.AddSingleton(options);
        }

        configure?.Invoke(options);

        builder.Services.TryAddSingleton(sp => new SagaOutboxRelayWorker(
            outboxStore: sp.GetService<ISagaOutboxStore>(),
            transport: sp.GetService<ISagaOutboxTransport>(),
            options: sp.GetRequiredService<SagaOutboxRelayOptions>(),
            logger: sp.GetService<ILogger<SagaOutboxRelayWorker>>(),
            telemetryObserver: sp.GetService<ISagaTelemetryObserver>()));

        if (!IsHostedServiceRegistered<SagaOutboxRelayWorker>(builder.Services))
        {
            builder.Services.AddHostedService(static sp => sp.GetRequiredService<SagaOutboxRelayWorker>());
        }

        return options;
    }

    private static bool IsHostedServiceRegistered<TWorker>(IServiceCollection services)
        where TWorker : class, IHostedService
    {
        for (int i = 0; i < services.Count; i++)
        {
            var d = services[i];
            if (d.ServiceType != typeof(IHostedService))
                continue;

            if (d.ImplementationType == typeof(TWorker) ||
                d.ImplementationInstance is TWorker ||
                d.ImplementationFactory?.Method.ReturnType == typeof(TWorker))
            {
                return true;
            }
        }
        return false;
    }
}
