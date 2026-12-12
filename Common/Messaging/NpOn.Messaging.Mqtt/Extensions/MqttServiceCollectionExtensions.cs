using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.MqttExtCm.Connections;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dependency injection and fluent builder extensions for MQTT 5.0 IoT messaging.
/// </summary>
public static class MqttServiceCollectionExtensions
{
    /// <summary>
    /// Registers MQTT connection options and <see cref="MqttDriver"/> on the fluent messaging builder.
    /// </summary>
    public static INpOnMessagingBuilder AddMqtt(
        this INpOnMessagingBuilder builder,
        string? brokerHost = null,
        int brokerPort = 1883,
        Action<MqttConnectOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new MqttConnectOptions();
        if (!string.IsNullOrWhiteSpace(brokerHost))
        {
            options.SetBroker(brokerHost, brokerPort);
        }

        configure?.Invoke(options);

        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(sp => new MqttDriver(sp.GetRequiredService<MqttConnectOptions>()));
        return builder;
    }

    /// <summary>
    /// Registers MQTT connection options and <see cref="MqttDriver"/> using a configuration callback.
    /// </summary>
    public static INpOnMessagingBuilder AddMqtt(
        this INpOnMessagingBuilder builder,
        Action<MqttConnectOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.AddMqtt(brokerHost: null, brokerPort: 1883, configure);
    }

    /// <summary>
    /// Compatibility extension registering MQTT services directly on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddMqtt(
        this IServiceCollection services,
        string? brokerHost = null,
        int brokerPort = 1883,
        Action<MqttConnectOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddMqtt(brokerHost, brokerPort, configure);
        return services;
    }

    /// <summary>
    /// Registers MQTT services directly on <see cref="IServiceCollection"/> using a configuration callback.
    /// </summary>
    public static IServiceCollection AddMqtt(
        this IServiceCollection services,
        Action<MqttConnectOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnMessaging().AddMqtt(configure);
        return services;
    }
}
