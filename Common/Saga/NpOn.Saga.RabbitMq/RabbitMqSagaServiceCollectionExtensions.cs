using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class RabbitMqResilienceOptions
{
    public int ConnectTimeoutMs { get; set; } = 1_500;
    public int TeardownTimeoutMs { get; set; } = 500;
    public string? ConnectionString { get; set; }
    public string? ExchangeName { get; set; }
}

/// <summary>
/// RabbitMQ broker and outbox relay plugin extensions on <see cref="ISagaPluginBuilder"/>.
/// Provides both canonical <c>UseResilientRabbitMq</c>/<c>UseRabbitMqOutboxRelay</c> fluent methods
/// and <c>WithResilientRabbitMq</c>/<c>WithSagaOutboxRelay</c> compatibility wrappers.
/// </summary>
public static class RabbitMqSagaServiceCollectionExtensions
{
    /// <summary>
    /// Registers resilient <see cref="IRabbitMqConnection"/>, <see cref="ISagaOutboxTransport"/>,
    /// and <see cref="ISagaDeliveryContextAccessor"/> on <see cref="ISagaPluginBuilder"/>.
    /// </summary>
    public static ISagaPluginBuilder UseResilientRabbitMq(
        this ISagaPluginBuilder builder,
        Action<RabbitMqResilienceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new RabbitMqResilienceOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);

        // Coexists cleanly with AddRabbitMq() via TryAddSingleton.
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

        builder.Services.TryAddSingleton<ISagaDeliveryContextAccessor, RabbitMqSagaDeliveryContextAccessor>();
        builder.Services.TryAddSingleton<ISagaOutboxTransport>(sp =>
            new RabbitMqSagaOutboxTransport(sp.GetService<IRabbitMqConnection>()));

        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UseResilientRabbitMq"/>.
    /// </summary>
    public static ISagaPluginBuilder WithResilientRabbitMq(
        this ISagaPluginBuilder builder,
        Action<RabbitMqResilienceOptions>? configure = null)
        => builder.UseResilientRabbitMq(configure);

    /// <summary>
    /// Registers <see cref="SagaOutboxRelayOptions"/>, <see cref="ISagaOutboxTransport"/> (if absent),
    /// and the <see cref="SagaOutboxRelayWorker"/> hosted service.
    /// </summary>
    public static ISagaPluginBuilder UseRabbitMqOutboxRelay(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxRelayOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton<ISagaDeliveryContextAccessor, RabbitMqSagaDeliveryContextAccessor>();
        builder.Services.TryAddSingleton<ISagaOutboxTransport>(sp =>
            new RabbitMqSagaOutboxTransport(sp.GetService<IRabbitMqConnection>()));

        builder.EnsureOutboxRelayWorkerRegistered(configure);
        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UseRabbitMqOutboxRelay"/>.
    /// </summary>
    public static ISagaPluginBuilder WithSagaOutboxRelay(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxRelayOptions>? configure = null)
        => builder.UseRabbitMqOutboxRelay(configure);
}
