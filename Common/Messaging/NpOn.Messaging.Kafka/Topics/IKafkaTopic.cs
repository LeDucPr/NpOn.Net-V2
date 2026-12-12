using Confluent.Kafka;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Topics;

/// <summary>
/// Provides the configured Kafka topic name and shared <see cref="ClientConfig"/>.
/// </summary>
public interface IKafkaTopic
{
    string GetTopicName();
    ClientConfig GetKafkaConfig();
}
