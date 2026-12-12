using System.Text;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// RabbitMQ implementation of <see cref="ISagaOutboxTransport"/> backed by <see cref="IRabbitMqConnection"/>
/// pooled confirm-enabled channels, mandatory publishing, <c>Basic.Return</c> forwarding, and DLX/DLQ topology setup.
/// </summary>
public sealed class RabbitMqSagaOutboxTransport : ISagaOutboxTransport, IDisposable
{
    private readonly IRabbitMqConnection? _rabbitMqConnection;
    private readonly AsyncLocal<IChannel?> _batchChannel = new();
    private int _disposed;

    public event Func<string?, long?, string, Task>? MessageReturnedAsync;
    public event Func<Task>? ReconnectedAsync;

    public RabbitMqSagaOutboxTransport(IRabbitMqConnection? rabbitMqConnection = null)
    {
        _rabbitMqConnection = rabbitMqConnection;
        if (_rabbitMqConnection != null)
        {
            _rabbitMqConnection.MessageReturnedAsync += OnRabbitMqMessageReturnedAsync;
            _rabbitMqConnection.ReconnectedAsync += OnRabbitMqReconnectedAsync;
        }
    }

    public async Task<IAsyncDisposable?> BeginBatchSessionAsync(
        SagaOutboxRelayOptions options,
        CancellationToken cancellationToken = default)
    {
        if (_rabbitMqConnection == null)
            throw new InvalidOperationException("IRabbitMqConnection is not configured.");

        var channel = await _rabbitMqConnection.RentPublishChannelAsync(cancellationToken).ConfigureAwait(false);
        if (channel == null || !channel.IsOpen)
        {
            if (channel != null)
            {
                await _rabbitMqConnection.ReturnPublishChannelAsync(channel).ConfigureAwait(false);
            }
            throw new InvalidOperationException("RabbitMQ publish channel is unavailable or closed.");
        }

        var previous = _batchChannel.Value;
        _batchChannel.Value = channel;
        return new BatchChannelSession(this, channel, previous);
    }

    public async Task EnsureTopologyAsync(
        SagaOutboxRelayOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await ExecuteWithChannelAsync(async channel =>
        {
            await channel.ExchangeDeclareAsync(
                exchange: options.DeadLetterExchangeName,
                type: ExchangeType.Direct,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            await channel.QueueDeclareAsync(
                queue: options.DeadLetterQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            await channel.QueueBindAsync(
                queue: options.DeadLetterQueueName,
                exchange: options.DeadLetterExchangeName,
                routingKey: options.DeadLetterRoutingKey,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!string.Equals(options.DeadLetterRoutingKey, options.DeadLetterQueueName, StringComparison.Ordinal))
            {
                await channel.QueueBindAsync(
                    queue: options.DeadLetterQueueName,
                    exchange: options.DeadLetterExchangeName,
                    routingKey: options.DeadLetterQueueName,
                    arguments: null,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await channel.ExchangeDeclareAsync(
                exchange: options.ExchangeName,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(options.DefaultQueueName))
            {
                var queueArgs = new Dictionary<string, object?>
                {
                    ["x-dead-letter-exchange"] = options.DeadLetterExchangeName,
                    ["x-dead-letter-routing-key"] = options.DeadLetterRoutingKey
                };

                await channel.QueueDeclareAsync(
                    queue: options.DefaultQueueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: queueArgs,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                await channel.QueueBindAsync(
                    queue: options.DefaultQueueName,
                    exchange: options.ExchangeName,
                    routingKey: "#",
                    arguments: null,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task PublishAsync(
        SagaOutboxRecord record,
        SagaOutboxRelayOptions options,
        string? traceId,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(options);

        await ExecuteWithChannelAsync(async channel =>
        {
            string routingKey = string.IsNullOrWhiteSpace(record.EntityKey)
                ? (string.IsNullOrWhiteSpace(record.EntityType) ? "unknown" : record.EntityType).ToLowerInvariant()
                : record.EntityKey;

            byte[] body = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(record.PayloadJson) ? "{}" : record.PayloadJson);
            DateTime utcCreated = record.CreatedAt.Kind == DateTimeKind.Utc
                ? record.CreatedAt
                : record.CreatedAt.ToUniversalTime();

            var headers = new Dictionary<string, object?>
            {
                ["x-outbox-id"] = record.OutboxId,
                ["x-entity-type"] = record.EntityType ?? "unknown",
                ["x-key-hash"] = record.KeyHash,
                ["x-entity-key"] = record.EntityKey,
                ["x-pre-version"] = record.PreVersion,
                ["x-post-version"] = record.PostVersion,
                ["x-sequence-number"] = record.SequenceNumber,
                ["x-dead-letter-exchange"] = options.DeadLetterExchangeName
            };
            if (!string.IsNullOrWhiteSpace(traceId))
                headers["x-trace-id"] = traceId;
            if (!string.IsNullOrWhiteSpace(correlationId))
                headers["x-correlation-id"] = correlationId;

            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                MessageId = record.SagaId.ToString("D"),
                Type = record.EventType,
                Timestamp = new AmqpTimestamp(new DateTimeOffset(utcCreated).ToUnixTimeSeconds()),
                Headers = headers
            };

            await channel.BasicPublishAsync(
                exchange: options.ExchangeName,
                routingKey: routingKey,
                mandatory: true,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TryPublishToDlqAsync(
        SagaOutboxRecord record,
        SagaOutboxRelayOptions options,
        string? traceId,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(options);

        if (_rabbitMqConnection == null)
            return false;

        try
        {
            await ExecuteWithChannelAsync(async channel =>
            {
                string dlqMsgId = $"dlq-{record.SagaId:D}";
                byte[] body = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(record.PayloadJson) ? "{}" : record.PayloadJson);
                var dlqHeaders = new Dictionary<string, object?>
                {
                    ["x-outbox-id"] = record.OutboxId,
                    ["x-entity-type"] = record.EntityType ?? "unknown",
                    ["x-key-hash"] = record.KeyHash,
                    ["x-entity-key"] = record.EntityKey,
                    ["x-pre-version"] = record.PreVersion,
                    ["x-post-version"] = record.PostVersion,
                    ["x-retry-count"] = record.RetryCount
                };
                if (!string.IsNullOrWhiteSpace(traceId))
                    dlqHeaders["x-trace-id"] = traceId;
                if (!string.IsNullOrWhiteSpace(correlationId))
                    dlqHeaders["x-correlation-id"] = correlationId;

                var properties = new BasicProperties
                {
                    Persistent = true,
                    ContentType = "application/json",
                    MessageId = dlqMsgId,
                    Type = record.EventType,
                    Headers = dlqHeaders
                };

                await channel.BasicPublishAsync(
                    exchange: options.DeadLetterExchangeName,
                    routingKey: options.DeadLetterRoutingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return true;
        }
        catch
        {
            return false;
        }
    }

    internal async Task PublishTypedEventAsync<TEvent>(
        SagaOutboxRecord record,
        CancellationToken cancellationToken)
        where TEvent : CommonMessageContent
    {
        if (_rabbitMqConnection == null)
            throw new InvalidOperationException("IRabbitMqConnection is not configured.");

        TEvent? content = JsonMode.FromJson<TEvent>(record.PayloadJson);
        if (content == null)
        {
            throw new InvalidOperationException(
                $"Failed to deserialize saga_outbox row {record.OutboxId} payload into {typeof(TEvent).Name}.");
        }

        var component = new RabbitMqComponent<TEvent>();
        string targetExchange = string.IsNullOrWhiteSpace(_rabbitMqConnection.ExchangeName)
            ? component.ExchangeName
            : _rabbitMqConnection.ExchangeName;

        if (_rabbitMqConnection is not RabbitMqConnection rmqConn || !rmqConn.IsQueueCached(targetExchange, component.QueueName))
        {
            await _rabbitMqConnection.AddDefaultQueue(targetExchange, component.QueueName).ConfigureAwait(false);
        }

        var eventHeaders = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-outbox-id"] = record.OutboxId.ToString(),
            ["x-entity-type"] = record.EntityType,
            ["x-key-hash"] = record.KeyHash.ToString(),
            ["x-entity-key"] = record.EntityKey,
            ["x-pre-version"] = record.PreVersion.ToString(),
            ["x-post-version"] = record.PostVersion.ToString(),
            ["x-sequence-number"] = record.SequenceNumber.ToString()
        };

        var typedActivity = System.Diagnostics.Activity.Current;
        string? typedTraceId = typedActivity != null && typedActivity.TraceId != default
            ? typedActivity.TraceId.ToString()
            : null;
        if (!string.IsNullOrWhiteSpace(typedTraceId))
            eventHeaders["x-trace-id"] = typedTraceId;

        var mqEvent = new RabbitMqEvent<TEvent>
        {
            MessageId = record.SagaId,
            EventType = record.EventType,
            Timestamp = record.CreatedAt.Kind == DateTimeKind.Utc
                ? record.CreatedAt
                : record.CreatedAt.ToUniversalTime(),
            MessageContent = content,
            Headers = eventHeaders
        };

        var typedPropsHeaders = new Dictionary<string, object?>
        {
            ["x-outbox-id"] = record.OutboxId,
            ["x-entity-type"] = record.EntityType,
            ["x-key-hash"] = record.KeyHash,
            ["x-entity-key"] = record.EntityKey,
            ["x-pre-version"] = record.PreVersion,
            ["x-post-version"] = record.PostVersion,
            ["x-sequence-number"] = record.SequenceNumber
        };
        if (!string.IsNullOrWhiteSpace(typedTraceId))
            typedPropsHeaders["x-trace-id"] = typedTraceId;

        byte[] body = ProtoBufMode.ProtoBufSerialize(mqEvent);
        var props = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/x-protobuf",
            MessageId = record.SagaId.ToString("D"),
            Type = record.EventType,
            Timestamp = new AmqpTimestamp(new DateTimeOffset(mqEvent.Timestamp).ToUnixTimeSeconds()),
            Headers = typedPropsHeaders
        };

        string routingKey = $"{targetExchange}.{component.QueueName}";
        await ExecuteWithChannelAsync(channel =>
            channel.BasicPublishAsync(
                exchange: targetExchange,
                routingKey: routingKey,
                mandatory: true,
                basicProperties: props,
                body: body,
                cancellationToken: cancellationToken).AsTask(),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteWithChannelAsync(Func<IChannel, Task> action, CancellationToken cancellationToken)
    {
        var active = _batchChannel.Value;
        if (active is { IsOpen: true })
        {
            await action(active).ConfigureAwait(false);
            return;
        }

        if (_rabbitMqConnection == null)
            throw new InvalidOperationException("IRabbitMqConnection is not configured.");

        var rented = await _rabbitMqConnection.RentPublishChannelAsync(cancellationToken).ConfigureAwait(false);
        if (rented == null || !rented.IsOpen)
        {
            if (rented != null)
            {
                await _rabbitMqConnection.ReturnPublishChannelAsync(rented).ConfigureAwait(false);
            }
            throw new InvalidOperationException("RabbitMQ publish channel is unavailable or closed.");
        }

        try
        {
            await action(rented).ConfigureAwait(false);
        }
        finally
        {
            await _rabbitMqConnection.ReturnPublishChannelAsync(rented).ConfigureAwait(false);
        }
    }

    private Task OnRabbitMqReconnectedAsync()
    {
        var handler = ReconnectedAsync;
        return handler != null ? handler() : Task.CompletedTask;
    }

    private Task OnRabbitMqMessageReturnedAsync(BasicReturnEventArgs args)
    {
        string reason = $"{args.ReplyCode}:{args.ReplyText} (Exchange={args.Exchange}, RoutingKey={args.RoutingKey})";
        string? messageId = args.BasicProperties?.MessageId;
        long? outboxId = null;

        if (args.BasicProperties?.Headers != null &&
            args.BasicProperties.Headers.TryGetValue("x-outbox-id", out var rawOutboxId) &&
            rawOutboxId != null)
        {
            if (long.TryParse(rawOutboxId.ToString(), out long parsedId))
                outboxId = parsedId;
        }

        var handler = MessageReturnedAsync;
        return handler != null ? handler(messageId, outboxId, reason) : Task.CompletedTask;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        if (_rabbitMqConnection != null)
        {
            _rabbitMqConnection.MessageReturnedAsync -= OnRabbitMqMessageReturnedAsync;
            _rabbitMqConnection.ReconnectedAsync -= OnRabbitMqReconnectedAsync;
        }
    }

    private sealed class BatchChannelSession(
        RabbitMqSagaOutboxTransport owner,
        IChannel channel,
        IChannel? previous) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            owner._batchChannel.Value = previous;
            if (owner._rabbitMqConnection != null)
            {
                await owner._rabbitMqConnection.ReturnPublishChannelAsync(channel).ConfigureAwait(false);
            }
        }
    }
}
