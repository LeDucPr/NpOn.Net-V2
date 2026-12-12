using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Adapts <see cref="RabbitMqDeliveryMetadata"/> to the transport-neutral <see cref="ISagaDeliveryMetadata"/> port.
/// </summary>
public sealed class RabbitMqDeliveryMetadataAdapter(RabbitMqDeliveryMetadata inner) : ISagaDeliveryMetadata
{
    private readonly RabbitMqDeliveryMetadata _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public string? MessageId => _inner.MessageId;
    public string? EventType => _inner.EventType;

    public string? TryGetHeaderString(string headerName) => _inner.TryGetHeaderString(headerName);

    public long? TryGetHeaderInt64(string headerName) => _inner.TryGetHeaderInt64(headerName);
}

/// <summary>
/// Reads the ambient <see cref="RabbitMqDeliveryContext.Current"/> and exposes it via <see cref="ISagaDeliveryContextAccessor"/>.
/// </summary>
public sealed class RabbitMqSagaDeliveryContextAccessor : ISagaDeliveryContextAccessor
{
    public static RabbitMqSagaDeliveryContextAccessor Instance { get; } = new();

    public ISagaDeliveryMetadata? Current =>
        RabbitMqDeliveryContext.Current is { } metadata
            ? new RabbitMqDeliveryMetadataAdapter(metadata)
            : null;
}
