namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Transport-neutral delivery metadata exposed to <see cref="SagaInboxConsumerDecorator{TEvent}"/>.
/// </summary>
public interface ISagaDeliveryMetadata
{
    /// <summary>
    /// Gets the broker message identifier when supplied by the transport.
    /// </summary>
    string? MessageId { get; }

    /// <summary>
    /// Gets the event type name when supplied by the transport.
    /// </summary>
    string? EventType { get; }

    /// <summary>
    /// Reads a string-valued transport or event header by name.
    /// </summary>
    string? TryGetHeaderString(string headerName);

    /// <summary>
    /// Reads an <see cref="long"/>-valued transport or event header by name.
    /// </summary>
    long? TryGetHeaderInt64(string headerName);
}

/// <summary>
/// Ambient delivery context accessor port implemented by broker packages (e.g. <c>NpOn.Saga.RabbitMq</c>).
/// </summary>
public interface ISagaDeliveryContextAccessor
{
    /// <summary>
    /// Gets the current ambient delivery metadata for the active message handler, if any.
    /// </summary>
    ISagaDeliveryMetadata? Current { get; }
}
