using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Senders;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceDomain.Domains;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using ProtoBuf;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

public interface ITrackerLogBatchSink
{
    Task<bool> WriteBatchAsync(
        ETrackerSeverityBucket bucket,
        IReadOnlyList<SystemLog> batch,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Kafka batch notification event emitted alongside ClickHouse log persistence.
/// </summary>
[ProtoContract]
public sealed record TrackerLogKafkaBatchEvent : CommonMessageContent
{
    [ProtoMember(1)] public string Topic { get; set; } = string.Empty;
    [ProtoMember(2)] public int SeverityBucket { get; set; }
    [ProtoMember(3)] public int Count { get; set; }
    [ProtoMember(4)] public DateTime TimestampUtc { get; set; }
}

public sealed class ClickHouseKafkaTrackerLogSink(
    ILogger<ClickHouseKafkaTrackerLogSink> logger,
    IClickHouseFactoryWrapper? clickHouseFactoryWrapper = null,
    IKafkaProducer? kafkaProducer = null
) : ITrackerLogBatchSink
{
    private const int MaxKafkaBatchChunkSize = 100;

    public async Task<bool> WriteBatchAsync(
        ETrackerSeverityBucket bucket,
        IReadOnlyList<SystemLog> batch,
        CancellationToken cancellationToken = default)
    {
        if (batch.Count == 0)
            return true;

        bool clickHouseSucceeded = true;

        if (clickHouseFactoryWrapper != null)
        {
            const int maxAttempts = 2;
            clickHouseSucceeded = false;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    var result = await clickHouseFactoryWrapper.Add(batch);
                    if (result?.Status == true)
                    {
                        clickHouseSucceeded = true;
                        TrackerLogMetrics.SetClickHouseEnabled(true);
                        break;
                    }

                    logger.LogError(
                        "ClickHouse batch insert failed (attempt {Attempt}/{Max}) for severity partition {Bucket} (Count={Count}, Status={Status}, QueryTimeMs={QueryTimeMs})",
                        attempt,
                        maxAttempts,
                        bucket,
                        batch.Count,
                        result?.Status,
                        result?.QueryTimeMilliseconds);
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "ClickHouse batch insert threw exception (attempt {Attempt}/{Max}) for severity partition {Bucket} (Count={Count})",
                        attempt,
                        maxAttempts,
                        bucket,
                        batch.Count);
                }

                if (attempt < maxAttempts)
                {
                    await Task.Delay(150 * attempt, cancellationToken).ConfigureAwait(false);
                }
            }

            if (!clickHouseSucceeded)
            {
                TrackerLogMetrics.SetClickHouseEnabled(false);
            }
        }
        else
        {
            TrackerLogMetrics.SetClickHouseEnabled(false);
        }

        if (kafkaProducer != null)
        {
            try
            {
                string topic = TrackerLogPartitionChannelOptions.GetKafkaTopic(bucket);
                string bucketLabel = bucket.ToBucketLabel();
                for (int offset = 0; offset < batch.Count; offset += MaxKafkaBatchChunkSize)
                {
                    int chunkCount = Math.Min(MaxKafkaBatchChunkSize, batch.Count - offset);
                    IReadOnlyList<SystemLog> chunk;
                    if (offset == 0 && chunkCount == batch.Count)
                    {
                        chunk = batch;
                    }
                    else
                    {
                        var slice = new List<SystemLog>(chunkCount);
                        for (int i = 0; i < chunkCount; i++)
                            slice.Add(batch[offset + i]);
                        chunk = slice;
                    }

                    var kafkaEvent = new KafkaEvent<TrackerLogKafkaBatchEvent>
                    {
                        EventType = topic,
                        StringContent = JsonSerializer.Serialize(new
                        {
                            topic,
                            severity_bucket = bucketLabel,
                            count = chunk.Count,
                            logs = chunk
                        }),
                        Headers = new Dictionary<string, string>
                        {
                            ["kafka_topic"] = topic,
                            ["severity_bucket"] = bucketLabel,
                            ["batch_count"] = chunk.Count.ToString(CultureInfo.InvariantCulture)
                        },
                        MessageContent = new TrackerLogKafkaBatchEvent
                        {
                            Topic = topic,
                            SeverityBucket = (int)bucket,
                            Count = chunk.Count,
                            TimestampUtc = DateTime.UtcNow
                        }
                    };
                    kafkaProducer.AddEvent(kafkaEvent);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Kafka partition publish failed for severity partition {Bucket} (Count={Count})",
                    bucket,
                    batch.Count);
            }
        }

        return clickHouseSucceeded;
    }
}
