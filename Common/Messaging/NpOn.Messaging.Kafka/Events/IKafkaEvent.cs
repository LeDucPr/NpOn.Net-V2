namespace Common.Infrastructures.NpOn.KafkaExtCm.Events;

/// <summary>
/// Contract for Kafka envelope messages dispatched through <see cref="Senders.IKafkaProducer"/>.
/// </summary>
public interface IKafkaEvent
{
    Guid MessageId { get; set; }
    string? StringContent { get; set; }
    string? EventType { get; set; }
    DateTime Timestamp { get; set; }
    Dictionary<string, string>? Headers { get; set; }
    string? PartitionKey { get => null; set { } }
}
