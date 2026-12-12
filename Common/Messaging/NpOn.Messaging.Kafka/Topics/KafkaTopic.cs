using Common.Infrastructures.NpOn.KafkaExtCm.Configs;
using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Topics;

/// <summary>
/// Encapsulates Kafka topic metadata and idempotent topic creation via Confluent AdminClient.
/// </summary>
public class KafkaTopic(
    ClientConfig config,
    int partitions = 1,
    short replicationFactor = 1,
    Dictionary<int, List<int>>? replicasAssignments = null
) : IKafkaTopic
{
    private string _topicName = string.Empty;

    public string GetTopicName() => _topicName;
    public ClientConfig GetKafkaConfig() => config;

    /// <summary>
    /// Creates a <see cref="KafkaTopic"/> synchronously without blocking DI registration on broker network I/O.
    /// Call <see cref="EnsureTopicCreatedAsync"/> during hosted startup to ensure the topic exists on the broker.
    /// </summary>
    public static KafkaTopic CreateDeferred(
        ClientConfig config,
        string topicName,
        int partitions = 1,
        short replicationFactor = 1,
        Dictionary<int, List<int>>? replicasAssignments = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var topicInstance = new KafkaTopic(config, partitions, replicationFactor, replicasAssignments)
        {
            _topicName = topicName ?? string.Empty
        };
        return topicInstance;
    }

    /// <summary>
    /// Creates a <see cref="KafkaTopic"/> and asynchronously ensures the topic exists in the Kafka cluster.
    /// </summary>
    public static async Task<KafkaTopic> Create(
        ClientConfig config,
        string topicName,
        int partitions = 1,
        short replicationFactor = 1,
        Dictionary<int, List<int>>? replicasAssignments = null)
    {
        var topicInstance = CreateDeferred(config, topicName, partitions, replicationFactor, replicasAssignments);
        await topicInstance.EnsureTopicCreatedAsync().ConfigureAwait(false);
        return topicInstance;
    }

    /// <summary>
    /// Ensures the configured topic exists on the Kafka broker if a topic name has been provided.
    /// </summary>
    public Task EnsureTopicCreatedAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_topicName) || cancellationToken.IsCancellationRequested)
            return Task.CompletedTask;

        return CreateTopicAsync(_topicName);
    }

    private async Task CreateTopicAsync(string topicName)
    {
        _topicName = topicName;
        using var adminClient = new AdminClientBuilder(config).Build();
        try
        {
            var configs = KafkaDefaultConfig.TopicConfigs.GetAllConfigAsString();

            if (replicasAssignments is { Count: > 0 })
            {
                await adminClient.CreateTopicsAsync([
                    new TopicSpecification
                    {
                        Name = topicName,
                        NumPartitions = -1,
                        ReplicationFactor = replicationFactor,
                        ReplicasAssignments = replicasAssignments,
                        Configs = configs
                    }
                ]).ConfigureAwait(false);
                return;
            }

            await adminClient.CreateTopicsAsync([
                new TopicSpecification
                {
                    Name = topicName,
                    NumPartitions = partitions,
                    ReplicationFactor = replicationFactor,
                    Configs = configs
                }
            ]).ConfigureAwait(false);
        }
        catch (CreateTopicsException)
        {
            // Topic already exists or broker auto-creation handles it.
        }
    }
}
