using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.NatsExtCm.Connections;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dependency injection and fluent builder extensions for NATS and JetStream messaging.
/// </summary>
public static class NatsServiceCollectionExtensions
{
    /// <summary>
    /// Registers NATS connection options and <see cref="NatsDriver"/> on the fluent messaging builder.
    /// </summary>
    public static INpOnMessagingBuilder AddNats(
        this INpOnMessagingBuilder builder,
        string? url = null,
        Action<NatsConnectOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new NatsConnectOptions();
        if (!string.IsNullOrWhiteSpace(url))
        {
            options.SetUrl(url);
        }

        configure?.Invoke(options);

        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(sp => new NatsDriver(sp.GetRequiredService<NatsConnectOptions>()));
        return builder;
    }

    /// <summary>
    /// Registers NATS connection options and <see cref="NatsDriver"/> using a configuration callback.
    /// </summary>
    public static INpOnMessagingBuilder AddNats(
        this INpOnMessagingBuilder builder,
        Action<NatsConnectOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.AddNats(url: null, configure);
    }

    /// <summary>
    /// Compatibility extension registering NATS services directly on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddNats(
        this IServiceCollection services,
        string? url = null,
        Action<NatsConnectOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddNats(url, configure);
        return services;
    }

    /// <summary>
    /// Registers NATS services directly on <see cref="IServiceCollection"/> using a configuration callback.
    /// </summary>
    public static IServiceCollection AddNats(
        this IServiceCollection services,
        Action<NatsConnectOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnMessaging().AddNats(configure);
        return services;
    }
}
