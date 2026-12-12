using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// RabbitMQ convenience helpers for constructing <see cref="SagaInboxConsumerDecorator{TEvent}"/>
/// wired with <see cref="RabbitMqSagaDeliveryContextAccessor"/>.
/// </summary>
public static class SagaInboxRabbitMqExtensions
{
    public static SagaInboxConsumerDecorator<TEvent> DecorateWithInbox<TEvent>(
        this ISagaInboxStore inboxStore,
        Func<TEvent, ISagaDeliveryMetadata?, SagaInboxEnvelope> envelopeFactory,
        ILogger? logger = null,
        ISagaTelemetryObserver? telemetryObserver = null,
        ISagaDeliveryContextAccessor? deliveryContextAccessor = null)
    {
        ArgumentNullException.ThrowIfNull(inboxStore);
        ArgumentNullException.ThrowIfNull(envelopeFactory);

        return new SagaInboxConsumerDecorator<TEvent>(
            inboxStore,
            envelopeFactory,
            deliveryContextAccessor ?? RabbitMqSagaDeliveryContextAccessor.Instance,
            logger,
            telemetryObserver);
    }
}
