using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.RabbitMqAppExtUse;

/// <summary>
/// Configuration options for registering RabbitMQ connection and producer services.
/// </summary>
public sealed class RabbitMqMessagingOptions
{
    public string? ConnectionString { get; set; }
    public string? ExchangeName { get; set; }
}

/// <summary>
/// Dependency injection and fluent builder extensions for RabbitMQ messaging.
/// </summary>
public static class RabbitMqServiceCollectionExtensions
{
    /// <summary>
    /// Registers RabbitMQ connection and producer services on the fluent messaging builder.
    /// Connection instantiation occurs inside the DI singleton factory so container disposal and logging are preserved.
    /// </summary>
    public static INpOnMessagingBuilder AddRabbitMq(
        this INpOnMessagingBuilder builder,
        Action<RabbitMqMessagingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return AddRabbitMqCore(builder, configure);
    }

    /// <summary>
    /// Registers RabbitMQ connection and producer services using explicit parameters.
    /// </summary>
    public static INpOnMessagingBuilder AddRabbitMq(
        this INpOnMessagingBuilder builder,
        string? rabbitMqConnectString = null,
        string? exchangeName = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return AddRabbitMqCore(builder, options =>
        {
            options.ConnectionString = rabbitMqConnectString;
            options.ExchangeName = exchangeName;
        });
    }

    private static INpOnMessagingBuilder AddRabbitMqCore(
        INpOnMessagingBuilder builder,
        Action<RabbitMqMessagingOptions>? configure)
    {

        var options = new RabbitMqMessagingOptions();
        configure?.Invoke(options);

        string connectionString = !string.IsNullOrWhiteSpace(options.ConnectionString)
            ? options.ConnectionString
            : EApplicationConfiguration.RabbitMqConnection.GetAppSettingConfig().AsDefaultString();

        string exchangeName = !string.IsNullOrWhiteSpace(options.ExchangeName)
            ? options.ExchangeName
            : EApplicationConfiguration.RabbitMqExchangeName.GetAppSettingConfig().AsDefaultString();

        builder.Services.TryAddSingleton<IRabbitMqConnection>(sp => new RabbitMqConnection(
            connectionString,
            exchangeName,
            sp.GetService<ILogger<RabbitMqConnection>>()));

        builder.Services.TryAddSingleton<IRabbitMqProducer, RabbitMqProducer>();

        return builder;
    }

    /// <summary>
    /// Compatibility extension registering RabbitMQ services directly on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddRabbitMq(
        this IServiceCollection services,
        string? rabbitMqConnectString = null,
        string? exchangeName = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddRabbitMq(rabbitMqConnectString, exchangeName);
        return services;
    }

    /// <summary>
    /// Registers RabbitMQ services directly on <see cref="IServiceCollection"/> using an options callback.
    /// </summary>
    public static IServiceCollection AddRabbitMq(
        this IServiceCollection services,
        Action<RabbitMqMessagingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnMessaging().AddRabbitMq(configure);
        return services;
    }
}
