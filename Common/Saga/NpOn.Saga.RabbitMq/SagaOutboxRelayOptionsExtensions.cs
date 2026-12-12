using Common.Extensions.NpOn.CommonGrpcContract;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// RabbitMQ typed Protobuf publisher registration extensions on <see cref="SagaOutboxRelayOptions"/>.
/// </summary>
public static class SagaOutboxRelayOptionsExtensions
{
    /// <summary>
    /// Registers a typed <c>RabbitMqEvent&lt;TEvent&gt;</c> Protobuf publisher route so
    /// existing <c>RabbitMqConsumer&lt;TEvent&gt;</c> queues receive relayed outbox events seamlessly.
    /// </summary>
    public static SagaOutboxRelayOptions RegisterTypedEvent<TEvent>(
        this SagaOutboxRelayOptions options,
        string? eventTypeName = null)
        where TEvent : CommonMessageContent
    {
        ArgumentNullException.ThrowIfNull(options);

        string key = string.IsNullOrWhiteSpace(eventTypeName) ? typeof(TEvent).Name : eventTypeName.Trim();
        return options.RegisterCustomPublisher(key, static (record, transport, ct) =>
        {
            if (transport is not RabbitMqSagaOutboxTransport rmqTransport)
            {
                throw new InvalidOperationException(
                    $"Typed RabbitMQ outbox event '{typeof(TEvent).Name}' requires {nameof(RabbitMqSagaOutboxTransport)}.");
            }

            return rmqTransport.PublishTypedEventAsync<TEvent>(record, ct);
        });
    }
}
