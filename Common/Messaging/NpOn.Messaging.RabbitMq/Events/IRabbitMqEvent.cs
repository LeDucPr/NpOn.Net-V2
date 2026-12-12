namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Events;

/// <summary>
/// Contract for RabbitMQ envelope messages dispatched through <see cref="Senders.IRabbitMqProducer"/>.
/// </summary>
public interface IRabbitMqEvent
{
    Guid MessageId { get; set; }
    string? StringContent { get; set; }
    string? EventType { get; set; }
    DateTime Timestamp { get; set; }
    Dictionary<string, string>? Headers { get; set; }
}
