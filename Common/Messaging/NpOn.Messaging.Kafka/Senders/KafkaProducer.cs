using System.Collections.Concurrent;
using System.Threading.Channels;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Topics;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Senders;

public readonly record struct KafkaEventMetadata(string TopicName, string PartitionName, string DefaultRoutingKey);

/// <summary>
/// Bounded channel-backed Kafka producer with LZ4 batching, idempotent delivery, and automatic partition routing.
/// </summary>
public class KafkaProducer : IKafkaProducer, IDisposable
{
    private const int DefaultChannelCapacity = 10_000;
    private const int DefaultLingerMs = 5;
    private const int DefaultBatchSizeBytes = 65_536;
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);

    private static readonly ConcurrentDictionary<Type, KafkaEventMetadata?> MetadataCache = new();

    private readonly IKafkaTopic _kafkaTopic;
    private readonly IProducer<string, byte[]> _producer;
    private readonly ILogger<KafkaProducer>? _logger;
    private readonly Channel<(IKafkaEvent Event, bool IsCompress, string? PartitionKey)> _produceChannel;
    private readonly Task _drainTask;
    private volatile bool _disposed;

    public KafkaProducer(IKafkaTopic kafkaTopic, ILogger<KafkaProducer>? logger = null)
    {
        _kafkaTopic = kafkaTopic ?? throw new ArgumentNullException(nameof(kafkaTopic));
        _logger = logger;

        var config = CreateOptimizedProducerConfig(kafkaTopic.GetKafkaConfig());
        _producer = new ProducerBuilder<string, byte[]>(config).Build();

        _produceChannel = Channel.CreateBounded<(IKafkaEvent, bool, string?)>(
            new BoundedChannelOptions(DefaultChannelCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });

        _drainTask = Task.Run(DrainProduceChannelAsync);
    }

    public static ProducerConfig CreateOptimizedProducerConfig(ClientConfig baseConfig)
    {
        ArgumentNullException.ThrowIfNull(baseConfig);
        return new ProducerConfig(baseConfig)
        {
            LingerMs = DefaultLingerMs,
            BatchSize = DefaultBatchSizeBytes,
            CompressionType = CompressionType.Lz4,
            EnableIdempotence = true,
            Acks = Acks.All
        };
    }

    public static KafkaEventMetadata? ResolveEventMetadata(Type eventType)
    {
        return MetadataCache.GetOrAdd(eventType, static type =>
        {
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(KafkaEvent<>))
                return null;

            Type messageContentType = type.GetGenericArguments()[0];
            string? fullName = messageContentType.FullName;
            if (string.IsNullOrWhiteSpace(fullName))
                return null;

            string[] parts = fullName.Split('.');
            if (parts.Length < 2)
                return null;

            string? configuredTopic = EApplicationConfiguration.KafkaTopicName.GetAppSettingConfig();
            string topicName = string.IsNullOrWhiteSpace(configuredTopic) ? parts[^2] : configuredTopic;
            string partitionName = parts[^1];
            string routingKey = $"{topicName}.{partitionName}";
            return new KafkaEventMetadata(topicName, partitionName, routingKey);
        });
    }

    public static string ResolvePartitionKey(IKafkaEvent @event, string defaultRoutingKey, string? explicitPartitionKey = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPartitionKey))
            return explicitPartitionKey;

        if (!string.IsNullOrWhiteSpace(@event.PartitionKey))
            return @event.PartitionKey;

        if (@event.Headers != null &&
            @event.Headers.TryGetValue("PartitionKey", out var headerKey) &&
            !string.IsNullOrWhiteSpace(headerKey))
            return headerKey;

        if (@event.MessageId != Guid.Empty)
            return @event.MessageId.ToString("N");

        return defaultRoutingKey;
    }

    public void AddEvent(IKafkaEvent @event, bool isCompress = false)
    {
        AddEvent(@event, isCompress, partitionKey: null);
    }

    public void AddEvent(IKafkaEvent @event, bool isCompress, string? partitionKey)
    {
        if (_disposed || @event == null)
            return;

        if (!_produceChannel.Writer.TryWrite((@event, isCompress, partitionKey)))
        {
            _ = _produceChannel.Writer.WriteAsync((@event, isCompress, partitionKey));
        }
    }

    private async Task DrainProduceChannelAsync()
    {
        var reader = _produceChannel.Reader;
        try
        {
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var item))
                {
                    DispatchToProducer(item.Event, item.IsCompress, item.PartitionKey);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "KafkaProducer drain loop encountered an unexpected error.");
        }
    }

    public static string ResolveTopicName(IKafkaEvent @event, string? configuredTopic, string defaultTopicName)
    {
        if (@event.Headers != null &&
            @event.Headers.TryGetValue("kafka_topic", out string? headerTopic) &&
            !string.IsNullOrWhiteSpace(headerTopic))
        {
            return headerTopic.Trim();
        }

        if (!string.IsNullOrWhiteSpace(@event.EventType))
        {
            string eventType = @event.EventType.Trim();
            if (eventType.StartsWith("npon.logs.", StringComparison.OrdinalIgnoreCase))
                return eventType.ToLowerInvariant();

            if (eventType.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                eventType.Contains("critical", StringComparison.OrdinalIgnoreCase))
                return "npon.logs.error";

            if (eventType.Contains("warn", StringComparison.OrdinalIgnoreCase))
                return "npon.logs.warning";

            if (eventType.Equals("normal", StringComparison.OrdinalIgnoreCase) ||
                eventType.EndsWith(".normal", StringComparison.OrdinalIgnoreCase))
                return "npon.logs.normal";
        }

        return string.IsNullOrWhiteSpace(configuredTopic) ? defaultTopicName : configuredTopic;
    }

    private void DispatchToProducer(IKafkaEvent @event, bool isCompress, string? explicitPartitionKey)
    {
        var metadata = ResolveEventMetadata(@event.GetType());
        if (metadata == null)
            return;

        string configuredTopic = _kafkaTopic.GetTopicName();
        string topicName = ResolveTopicName(@event, configuredTopic, metadata.Value.TopicName);
        string key = ResolvePartitionKey(@event, metadata.Value.DefaultRoutingKey, explicitPartitionKey);

        byte[] body;
        try
        {
            body = ProtoBufMode.ProtoBufSerialize(@event, isCompress);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "KafkaProducer serialization failed for event {EventType}.", @event.GetType().Name);
            return;
        }

        var message = new Message<string, byte[]>
        {
            Key = key,
            Value = body
        };

        try
        {
            _producer.Produce(topicName, message, HandleDeliveryReport);
        }
        catch (ProduceException<string, byte[]> ex) when (ex.Error.Code == ErrorCode.Local_QueueFull)
        {
            _producer.Poll(TimeSpan.FromMilliseconds(100));
            try
            {
                _producer.Produce(topicName, message, HandleDeliveryReport);
            }
            catch (Exception retryEx)
            {
                _logger?.LogError(retryEx, "KafkaProducer failed after Local_QueueFull retry on topic '{Topic}'.", topicName);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "KafkaProducer failed to enqueue message to topic '{Topic}'.", topicName);
        }
    }

    private void HandleDeliveryReport(DeliveryReport<string, byte[]> report)
    {
        if (report.Error.IsError)
        {
            _logger?.LogError(
                "KafkaProducer delivery failed for topic '{Topic}' partition {Partition}: {Reason}",
                report.Topic, report.Partition.Value, report.Error.Reason);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _produceChannel.Writer.TryComplete();

        try
        {
            _drainTask.Wait(FlushTimeout);
        }
        catch
        {
            // Ignore drain wait exceptions during shutdown
        }

        try
        {
            _producer.Flush(FlushTimeout);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "KafkaProducer flush during Dispose encountered an error.");
        }
        finally
        {
            _producer.Dispose();
        }
    }
}
