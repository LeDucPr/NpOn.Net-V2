using Common.Extensions.NpOn.Messaging;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dependency injection entry points for NpOn messaging and IoT broker providers.
/// </summary>
public static class NpOnMessagingServiceCollectionExtensions
{
    /// <summary>
    /// Initializes the fluent NpOn messaging builder for registering Kafka, RabbitMQ, NATS, MQTT, or ZeroMQ providers.
    /// </summary>
    public static INpOnMessagingBuilder AddNpOnMessaging(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new NpOnMessagingBuilder(services);
    }
}
