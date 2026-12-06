using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.KafkaExtCm.Configs;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Generics;
using Common.Infrastructures.NpOn.KafkaExtCm.Topics;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Receivers;

public abstract class KafkaConsumer<T> : KafkaComponent<T>, IKafkaConsumer<T>, IDisposable
    where T : CommonMessageContent
{
    private static readonly TimeSpan CommitInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ConsumePollTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ShutdownWaitTimeout = TimeSpan.FromSeconds(10);
    private const int CommitBatchThreshold = 50;

    private readonly ILogger<KafkaConsumer<T>>? _logger;
    private readonly IKafkaTopic _kafkaTopic;
    private IConsumer<string, byte[]>? _consumer;
    private CancellationTokenSource? _cts;
    private Task? _consumeLoopTask;
    private readonly bool _autoAck;
    private readonly ushort _prefetchCount; // for concurrency level
    private readonly ERabbitMqResponseType _responseType = ERabbitMqResponseType.BasicAck;

    private readonly KafkaPartitionOffsetTracker _offsetTracker = new();
    private readonly ConcurrentDictionary<TopicPartition, long> _pendingCommits = new();
    private int _pendingCommitCount;
    private volatile bool _disposed;

    protected Func<T, Task>? Handler;

    /// <summary>
    /// Optional dead-letter callback invoked when a message fails deserialization or is a poison message.
    /// If set and completes without throwing, the poison offset is marked completed so the partition can advance.
    /// </summary>
    protected Func<ConsumeResult<string, byte[]>, Exception, Task>? DeadLetterHandler;

    protected KafkaConsumer(IKafkaTopic kafkaTopic, ILogger<KafkaConsumer<T>>? logger = null
        , bool autoAck = true, ushort prefetchCount = 20
    )
    {
        _kafkaTopic = kafkaTopic;
        _logger = logger;
        _autoAck = autoAck;
        _prefetchCount = prefetchCount == 0 ? (ushort)1 : prefetchCount;

        AddHandler(); // same as RabbitMQ: set Handler before assigned consumer
        StartConsume();
    }

    private void StartConsume(bool isDecompress = false)
    {
        if (!IsEnableType) return;

        var config = new ConsumerConfig(_kafkaTopic.GetKafkaConfig());

        foreach (var item in KafkaDefaultConfig.ConsumerConfigs.Values)
        {
            if (config.All(x => x.Key != item.Key))
            {
                config.Set(item.Key, item.DefaultValue);
            }
        }

        config.AutoOffsetReset = AutoOffsetReset.Latest;

        if (string.IsNullOrEmpty(config.GroupId))
            config.GroupId = $"{TopicName}.{PartitionName}";

        config.EnableAutoCommit = false;
        config.EnableAutoOffsetStore = false;

        _consumer = new ConsumerBuilder<string, byte[]>(config)
            .SetPartitionsRevokedHandler((_, partitions) =>
            {
                FlushPendingCommits();
                foreach (var tpo in partitions)
                {
                    _offsetTracker.ResetPartition(tpo.TopicPartition);
                    _pendingCommits.TryRemove(tpo.TopicPartition, out long _);
                }
            })
            .SetPartitionsLostHandler((_, partitions) =>
            {
                foreach (var tpo in partitions)
                {
                    _offsetTracker.ResetPartition(tpo.TopicPartition);
                    _pendingCommits.TryRemove(tpo.TopicPartition, out long _);
                }
            })
            .Build();

        _consumer.Subscribe(TopicName);
        _cts = new CancellationTokenSource();
        _consumeLoopTask = Task.Run(() => ConsumeLoopAsync(isDecompress, _cts.Token));
    }

    private async Task ConsumeLoopAsync(bool isDecompress, CancellationToken token)
    {
        var semaphore = new SemaphoreSlim(_prefetchCount, _prefetchCount);
        var lastCommitUtc = DateTime.UtcNow;

        try
        {
            while (!token.IsCancellationRequested)
            {
                MaybeFlushPendingCommits(ref lastCommitUtc);

                await semaphore.WaitAsync(token).ConfigureAwait(false);

                ConsumeResult<string, byte[]>? cr;
                try
                {
                    cr = _consumer!.Consume(ConsumePollTimeout);
                }
                catch (OperationCanceledException)
                {
                    semaphore.Release();
                    break;
                }
                catch (ConsumeException ex)
                {
                    semaphore.Release();
                    _logger?.LogError(ex, "Kafka consume error: {Reason}", ex.Error.Reason);
                    continue;
                }
                catch
                {
                    semaphore.Release();
                    throw;
                }

                if (cr == null || cr.IsPartitionEOF)
                {
                    semaphore.Release();
                    continue;
                }

                // Register offset on consume thread BEFORE dispatching async worker so order is preserved
                _offsetTracker.Track(cr.TopicPartition, cr.Offset.Value);

                _ = ProcessMessageAsync(cr, isDecompress, semaphore);
            }
        }
        catch (OperationCanceledException)
        {
            // Stop loop gracefully
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "ConsumeLoop error: {Message}", ex.Message);
        }
        finally
        {
            // Gracefully wait until all active spawned tasks finish before final commit and close
            for (int i = 0; i < _prefetchCount; i++)
            {
                await semaphore.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            FlushPendingCommits();

            try
            {
                _consumer?.Close();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Error closing Kafka consumer.");
            }

            semaphore.Dispose();
        }
    }

    private async Task ProcessMessageAsync(ConsumeResult<string, byte[]> cr, bool isDecompress, SemaphoreSlim semaphore)
    {
        try
        {
            KafkaEvent<T>? fullEvent;
            try
            {
                fullEvent = ProtoBufMode.ProtoBufDeserialize<KafkaEvent<T>>(cr.Message.Value, isDecompress);
            }
            catch (Exception ex)
            {
                await HandlePoisonMessageAsync(cr, ex).ConfigureAwait(false);
                return;
            }

            if (fullEvent?.MessageContent == null)
            {
                await HandlePoisonMessageAsync(
                    cr,
                    new InvalidDataException($"Deserialized KafkaEvent<{typeof(T).Name}> had null MessageContent."))
                    .ConfigureAwait(false);
                return;
            }

            if (Handler != null)
            {
                await HandleMessageAsync(cr, fullEvent.MessageContent).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unexpected error processing Kafka message at {TopicPartitionOffset}.", cr.TopicPartitionOffset);
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task HandlePoisonMessageAsync(ConsumeResult<string, byte[]> cr, Exception ex)
    {
        _logger?.LogError(ex,
            "Poison/deserialization error on {Topic}[{Partition}]@{Offset}: {Message}",
            cr.Topic, cr.Partition.Value, cr.Offset.Value, ex.Message);

        if (DeadLetterHandler != null)
        {
            try
            {
                await DeadLetterHandler(cr, ex).ConfigureAwait(false);
                // Only advance past poison offset once DLQ handoff succeeded
                RecordOffsetCompleted(cr);
            }
            catch (Exception dlqEx)
            {
                _logger?.LogError(dlqEx,
                    "DeadLetterHandler failed for {Topic}[{Partition}]@{Offset}; offset will NOT be committed.",
                    cr.Topic, cr.Partition.Value, cr.Offset.Value);
            }
        }
    }

    private async Task HandleMessageAsync(ConsumeResult<string, byte[]> cr, T message)
    {
        try
        {
            await Handler!(message).ConfigureAwait(false);

            if (_autoAck)
            {
                RecordOffsetCompleted(cr);
            }
            else
            {
                CommitByResponseType(cr);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex,
                "Handler error at {Topic}[{Partition}]@{Offset}: {Message}. Offset held back to prevent silent data loss.",
                cr.Topic, cr.Partition.Value, cr.Offset.Value, ex.Message);
            // Do NOT mark offset completed so contiguous watermark never skips this failed offset
        }
    }

    private void CommitByResponseType(ConsumeResult<string, byte[]> cr)
    {
        switch (_responseType)
        {
            case ERabbitMqResponseType.BasicAck:
                RecordOffsetCompleted(cr);
                break;
            case ERabbitMqResponseType.BasicNack:
            case ERabbitMqResponseType.BasicReject:
            case ERabbitMqResponseType.Default:
            default:
                break;
        }
    }

    private void RecordOffsetCompleted(ConsumeResult<string, byte[]> cr)
    {
        if (_offsetTracker.TryMarkCompleted(cr.TopicPartition, cr.Offset.Value, out long highestContiguous))
        {
            long nextOffsetToConsume = highestContiguous + 1;
            _pendingCommits.AddOrUpdate(
                cr.TopicPartition,
                nextOffsetToConsume,
                (_, existing) => nextOffsetToConsume > existing ? nextOffsetToConsume : existing);
            Interlocked.Increment(ref _pendingCommitCount);
        }
    }

    private void MaybeFlushPendingCommits(ref DateTime lastCommitUtc)
    {
        if (_pendingCommits.IsEmpty)
            return;

        var now = DateTime.UtcNow;
        if (Volatile.Read(ref _pendingCommitCount) < CommitBatchThreshold &&
            now - lastCommitUtc < CommitInterval)
        {
            return;
        }

        FlushPendingCommits();
        lastCommitUtc = now;
    }

    private void FlushPendingCommits()
    {
        if (_consumer == null || _pendingCommits.IsEmpty)
            return;

        List<TopicPartitionOffset>? batch = null;
        foreach (var kvp in _pendingCommits)
        {
            if (_pendingCommits.TryRemove(kvp.Key, out long nextOffset))
            {
                batch ??= new List<TopicPartitionOffset>();
                var tpo = new TopicPartitionOffset(kvp.Key, new Offset(nextOffset));
                batch.Add(tpo);
                try
                {
                    _consumer.StoreOffset(tpo);
                }
                catch (KafkaException ex)
                {
                    _logger?.LogWarning(ex, "StoreOffset failed for {Tpo}: {Reason}", tpo, ex.Error.Reason);
                }
            }
        }

        Interlocked.Exchange(ref _pendingCommitCount, 0);

        if (batch is { Count: > 0 })
        {
            try
            {
                _consumer.Commit(batch);
            }
            catch (KafkaException ex)
            {
                _logger?.LogError(ex, "Batched Kafka commit error: {Reason}", ex.Error.Reason);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // Ignore cancellation errors during teardown
        }

        if (_consumeLoopTask != null)
        {
            try
            {
                _consumeLoopTask.Wait(ShutdownWaitTimeout);
            }
            catch
            {
                // Ignore loop wait exceptions during shutdown
            }
        }

        _consumer?.Dispose();
        _cts?.Dispose();
    }

    /// <summary>
    /// Similar to RabbitMQ: child class overrides to register message handler.
    /// </summary>
    public abstract void AddHandler();
}
