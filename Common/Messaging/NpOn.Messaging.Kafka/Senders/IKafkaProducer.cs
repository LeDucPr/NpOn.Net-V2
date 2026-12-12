using Common.Infrastructures.NpOn.KafkaExtCm.Events;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Senders;

/// <summary>
/// Asynchronous non-blocking Kafka event producer interface.
/// </summary>
public interface IKafkaProducer
{
    void AddEvent(IKafkaEvent @event, bool isCompress = false);
}
