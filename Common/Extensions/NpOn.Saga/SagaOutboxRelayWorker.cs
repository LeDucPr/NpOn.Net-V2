using System.Collections.Concurrent;
using System.Text;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Common.Extensions.NpOn.Saga;

public delegate Task SagaTypedOutboxPublishDelegate(
    SagaOutboxRecord record,
    IRabbitMqConnection connection,
    IChannel channel,
    CancellationToken cancellationToken);

/// <summary>
/// Configuration options for <see cref="SagaOutboxRelayWorker"/>.
/// </summary>
public sealed class SagaOutboxRelayOptions
{
    private readonly ConcurrentDictionary<string, SagaTypedOutboxPublishDelegate> _typedPublishers =
        new(StringComparer.Ordinal);

    public bool Enabled { get; set; } = true;
    public int BatchSize { get; set; } = 100;
    public int PollIntervalMs { get; set; } = 250;
    public int MaxRetryCount { get; set; } = 5;
    public int StaleProcessingRecoverySeconds { get; set; } = 120;
    public string ExchangeName { get; set; } = "npon.saga.events";
    public string DeadLetterExchangeName { get; set; } = "npon.saga.dlx";
    public string DeadLetterQueueName { get; set; } = "npon.saga.dlq";
    public string DeadLetterRoutingKey { get; set; } = "npon.saga.dlq";
    public string? DefaultQueueName { get; set; }

    /// <summary>
    /// Registers a typed <see cref="RabbitMqEvent{TEvent}"/> Protobuf publisher route so
    /// existing <c>RabbitMqConsumer&lt;TEvent&gt;</c> queues receive relayed outbox events seamlessly.
    /// </summary>
    public SagaOutboxRelayOptions RegisterTypedEvent<TEvent>(string? eventTypeName = null)
        where TEvent : CommonMessageContent
    {
        string key = string.IsNullOrWhiteSpace(eventTypeName) ? typeof(TEvent).Name : eventTypeName.Trim();
        var component = new RabbitMqComponent<TEvent>();

        _typedPublishers[key] = async (record, connection, channel, ct) =>
        {
            TEvent? content = JsonMode.FromJson<TEvent>(record.PayloadJson);
            if (content == null)
            {
                throw new InvalidOperationException(
                    $"Failed to deserialize saga_outbox row {record.OutboxId} payload into {typeof(TEvent).Name}.");
            }

            string targetExchange = string.IsNullOrWhiteSpace(connection.ExchangeName)
                ? component.ExchangeName
                : connection.ExchangeName;

            if (connection is not RabbitMqConnection rmqConn || !rmqConn.IsQueueCached(targetExchange, component.QueueName))
            {
                await connection.AddDefaultQueue(targetExchange, component.QueueName).ConfigureAwait(false);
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
            await channel.BasicPublishAsync(
                exchange: targetExchange,
                routingKey: routingKey,
                mandatory: true,
                basicProperties: props,
                body: body,
                cancellationToken: ct).ConfigureAwait(false);
        };

        return this;
    }

    internal bool TryGetTypedPublisher(string? eventType, out SagaTypedOutboxPublishDelegate? publisher)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            publisher = null;
            return false;
        }
        return _typedPublishers.TryGetValue(eventType, out publisher);
    }
}

/// <summary>
/// Resilient Transactional Outbox Relay background worker.
/// Uses singleton <see cref="IRabbitMqConnection.RentPublishChannelAsync"/> (confirm-enabled + <c>mandatory: true</c> + <c>BasicReturnAsync</c>),
/// enforces per-<c>(entity_type, key_hash)</c> head-of-line causal ordering via <c>NOT EXISTS</c>,
/// recovers stale <c>PROCESSING</c> claims (<see cref="EErrorCode.OutboxStaleClaimRecovered"/> = 531),
/// and preserves <c>saga_outbox(DEAD_LETTER) == RabbitMQ DLQ</c> via <c>PENDING_DLQ</c> (<see cref="EErrorCode.BrokerUnavailable"/> = 516).
/// </summary>
public sealed class SagaOutboxRelayWorker : BackgroundService
{
    private const int MaxTrackedReturns = 10_000;

    private readonly IPostgresFactoryWrapper? _postgresFactory;
    private readonly IRabbitMqConnection? _rabbitMqConnection;
    private readonly Func<SagaOutboxRecord, CancellationToken, Task>? _publishOverride;
    private readonly Func<SagaOutboxRecord, CancellationToken, Task<bool>>? _dlqPublishOverride;
    private readonly SagaOutboxRelayOptions _options;
    private readonly ILogger<SagaOutboxRelayWorker>? _logger;
    private readonly ISagaTelemetryObserver? _telemetryObserver;
    private readonly ConcurrentDictionary<string, string> _returnedMessages = new(StringComparer.Ordinal);

    private volatile bool _topologyDeclared;
    private DateTime _lastStaleRecoveryUtc = DateTime.MinValue;
    private DateTime _lastBrokerWarnUtc = DateTime.MinValue;

    public SagaOutboxRelayWorker(
        IPostgresFactoryWrapper? postgresFactory = null,
        IRabbitMqConnection? rabbitMqConnection = null,
        SagaOutboxRelayOptions? options = null,
        ILogger<SagaOutboxRelayWorker>? logger = null,
        Func<SagaOutboxRecord, CancellationToken, Task>? publishOverride = null,
        Func<SagaOutboxRecord, CancellationToken, Task<bool>>? dlqPublishOverride = null,
        ISagaTelemetryObserver? telemetryObserver = null)
    {
        _postgresFactory = postgresFactory;
        _rabbitMqConnection = rabbitMqConnection;
        _options = options ?? new SagaOutboxRelayOptions();
        _logger = logger;
        _publishOverride = publishOverride;
        _dlqPublishOverride = dlqPublishOverride;
        _telemetryObserver = telemetryObserver;

        if (_rabbitMqConnection != null)
        {
            _rabbitMqConnection.MessageReturnedAsync += OnMessageReturnedAsync;
            _rabbitMqConnection.ReconnectedAsync += OnConnectionReconnectedAsync;
        }
    }

    public override void Dispose()
    {
        if (_rabbitMqConnection != null)
        {
            _rabbitMqConnection.MessageReturnedAsync -= OnMessageReturnedAsync;
            _rabbitMqConnection.ReconnectedAsync -= OnConnectionReconnectedAsync;
        }
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger?.LogInformation("SagaOutboxRelayWorker is disabled by configuration.");
            return;
        }

        if (_postgresFactory == null)
        {
            _logger?.LogWarning("SagaOutboxRelayWorker has no IPostgresFactoryWrapper registered; worker exiting.");
            return;
        }

        _logger?.LogInformation(
            "SagaOutboxRelayWorker started (Exchange={Exchange}, DLX={Dlx}, BatchSize={BatchSize}, PollIntervalMs={PollMs}).",
            _options.ExchangeName, _options.DeadLetterExchangeName, _options.BatchSize, _options.PollIntervalMs);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RecoverStaleClaimsIfDueAsync(stoppingToken).ConfigureAwait(false);
                int processed = await ProcessBatchAsync(stoppingToken).ConfigureAwait(false);
                if (processed >= _options.BatchSize)
                    continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "SagaOutboxRelayWorker encountered an error during poll cycle; backing off.");
            }

            try
            {
                await Task.Delay(Math.Max(50, _options.PollIntervalMs), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> RecoverStaleClaimsAsync(CancellationToken cancellationToken = default)
    {
        if (_postgresFactory == null)
            return 0;

        cancellationToken.ThrowIfCancellationRequested();
        int staleSeconds = Math.Max(1, _options.StaleProcessingRecoverySeconds);

        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_new,
                retry_count = retry_count + 1,
                error_code = @error_code_stale,
                last_error = COALESCE(last_error, 'Recovered stale PROCESSING claim'),
                updated_at = CURRENT_TIMESTAMP
            WHERE status = @status_processing
              AND updated_at < CURRENT_TIMESTAMP - make_interval(secs => @stale_seconds)
            RETURNING outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_processing", ESagaOutboxStatus.Processing.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code_stale", (int)EErrorCode.OutboxStaleClaimRecovered, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("stale_seconds", staleSeconds, NpgsqlDbType.Integer)
        };

        var cmd = new NpOnDbCommand(EDb.Postgres, sql, parameters);
        var res = await _postgresFactory.ExecuteWithTransaction([cmd]).ConfigureAwait(false);
        if (res == null || !res.TryGetValue(cmd, out var wrapper))
            return 0;

        using (wrapper)
        {
            if (wrapper.Status && wrapper is INpOnTableWrapper table && table.RawData != null)
            {
                return table.RawData.Count;
            }
            return 0;
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken = default)
    {
        if (_postgresFactory == null)
            return 0;

        IChannel? channel = null;
        if (_publishOverride == null)
        {
            if (_rabbitMqConnection == null)
            {
                LogThrottledBrokerWarning();
                return 0;
            }

            try
            {
                channel = await _rabbitMqConnection.RentPublishChannelAsync(cancellationToken).ConfigureAwait(false);
                if (channel == null || !channel.IsOpen)
                {
                    if (channel != null)
                    {
                        await _rabbitMqConnection.ReturnPublishChannelAsync(channel).ConfigureAwait(false);
                        channel = null;
                    }
                    LogThrottledBrokerWarning();
                    return 0;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _topologyDeclared = false;
                LogThrottledBrokerWarning(ex);
                return 0;
            }
        }

        try
        {
            if (_publishOverride == null && channel != null)
            {
                await EnsureTopologyDeclaredAsync(channel, cancellationToken).ConfigureAwait(false);
            }

            // 1. Drain any PENDING_DLQ rows first so saga_outbox(DEAD_LETTER) == RabbitMQ DLQ holds strictly
            await DrainPendingDlqAsync(channel, cancellationToken).ConfigureAwait(false);

            // 2. Claim head-of-line causal batch (NEW or FAILED where no earlier pending row shares (entity_type, key_hash))
            var claimedRecords = await ClaimPendingBatchAsync(cancellationToken).ConfigureAwait(false);
            if (claimedRecords.Count == 0)
                return 0;

            int publishedCount = 0;
            var failedEntityKeys = new HashSet<(string EntityType, long KeyHash)>();

            foreach (var record in claimedRecords)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var entityKeyTuple = (record.EntityType, record.KeyHash);
                if (failedEntityKeys.Contains(entityKeyTuple))
                {
                    await ReleaseCausalFollowerAsync(record.OutboxId).ConfigureAwait(false);
                    continue;
                }

                long itemStart = System.Diagnostics.Stopwatch.GetTimestamp();
                string? traceId = ResolveTraceId();
                string correlationId = ResolveCorrelationId(record.SagaId);
                try
                {
                    if (_publishOverride != null)
                    {
                        await _publishOverride(record, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await PublishToRabbitMqAsync(record, channel!, cancellationToken).ConfigureAwait(false);
                    }

                    await MarkPublishedAsync(record.OutboxId).ConfigureAwait(false);
                    publishedCount++;

                    _telemetryObserver?.Observe(new SagaTelemetryEvent(
                        Stage: ESagaTelemetryStage.OutboxPublished,
                        EntityType: record.EntityType,
                        CompositeKey: record.EntityKey,
                        OperationName: record.EventType,
                        SagaId: record.SagaId,
                        TraceId: traceId,
                        CorrelationId: correlationId,
                        IsSuccess: true,
                        IsWarning: false,
                        DurationMs: System.Diagnostics.Stopwatch.GetElapsedTime(itemStart).TotalMilliseconds,
                        Summary: $"OutboxId={record.OutboxId}; PostVer={record.PostVersion}",
                        AffectedRows: 1));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await MarkTransientFailureAsync(record.OutboxId, record.RetryCount, "Worker shutting down before publish completion.").ConfigureAwait(false);
                    throw;
                }
                catch (Exception ex)
                {
                    failedEntityKeys.Add(entityKeyTuple);
                    _topologyDeclared = false;
                    int nextRetry = record.RetryCount + 1;

                    _logger?.LogWarning(
                        ex,
                        "Failed to publish saga_outbox OutboxId={OutboxId}, EntityType={EntityType}, EntityKey={EntityKey}, Retry={Retry}/{MaxRetry}.",
                        record.OutboxId, record.EntityType, record.EntityKey, nextRetry, _options.MaxRetryCount);

                    if (nextRetry < _options.MaxRetryCount)
                    {
                        string msgKey = record.SagaId.ToString("D");
                        string outboxKey = $"outbox:{record.OutboxId}";
                        string errMsg = (_returnedMessages.TryRemove(msgKey, out string? retReason) ||
                                         _returnedMessages.TryRemove(outboxKey, out retReason))
                            ? $"RabbitMQ Basic.Return: {retReason} ({ex.Message})"
                            : (ex.GetType().Name.Contains("Publish", StringComparison.OrdinalIgnoreCase)
                                ? $"RabbitMQ Basic.Return ({ex.GetType().Name}): {ex.Message}"
                                : ex.Message);
                        await MarkTransientFailureAsync(record.OutboxId, nextRetry, errMsg).ConfigureAwait(false);

                        _telemetryObserver?.Observe(new SagaTelemetryEvent(
                            Stage: ESagaTelemetryStage.OutboxTransientFailure,
                            EntityType: record.EntityType,
                            CompositeKey: record.EntityKey,
                            OperationName: record.EventType,
                            SagaId: record.SagaId,
                            TraceId: traceId,
                            CorrelationId: correlationId,
                            IsSuccess: false,
                            IsWarning: true,
                            DurationMs: System.Diagnostics.Stopwatch.GetElapsedTime(itemStart).TotalMilliseconds,
                            ErrorCode: EErrorCode.OutboxRelayTransientFailure.ToString(),
                            ErrorMessage: errMsg,
                            Summary: $"OutboxId={record.OutboxId}; Retry={nextRetry}/{_options.MaxRetryCount}",
                            AffectedRows: 0));
                    }
                    else
                    {
                        bool dlqAcked = await TryPublishToDlqAsync(record, channel, cancellationToken).ConfigureAwait(false);
                        if (dlqAcked)
                        {
                            await MarkDeadLetterAsync(record.OutboxId, nextRetry, ex.Message).ConfigureAwait(false);
                        }
                        else
                        {
                            await MarkPendingDlqAsync(record.OutboxId, nextRetry, ex.Message).ConfigureAwait(false);
                        }

                        _telemetryObserver?.Observe(new SagaTelemetryEvent(
                            Stage: ESagaTelemetryStage.OutboxDeadLetter,
                            EntityType: record.EntityType,
                            CompositeKey: record.EntityKey,
                            OperationName: record.EventType,
                            SagaId: record.SagaId,
                            TraceId: traceId,
                            CorrelationId: correlationId,
                            IsSuccess: false,
                            IsWarning: false,
                            DurationMs: System.Diagnostics.Stopwatch.GetElapsedTime(itemStart).TotalMilliseconds,
                            ErrorCode: (dlqAcked
                                ? EErrorCode.OutboxRelayMaxRetriesExceeded
                                : EErrorCode.BrokerUnavailable).ToString(),
                            ErrorMessage: ex.Message,
                            Summary: $"OutboxId={record.OutboxId}; Retry={nextRetry}/{_options.MaxRetryCount}; DlqAcked={dlqAcked}",
                            AffectedRows: 0));
                    }
                }
            }

            return publishedCount;
        }
        finally
        {
            if (channel != null && _rabbitMqConnection != null)
            {
                await _rabbitMqConnection.ReturnPublishChannelAsync(channel).ConfigureAwait(false);
            }
        }
    }

    private Task OnConnectionReconnectedAsync()
    {
        _topologyDeclared = false;
        return Task.CompletedTask;
    }

    private Task OnMessageReturnedAsync(BasicReturnEventArgs args)
    {
        if (_returnedMessages.Count > MaxTrackedReturns)
            _returnedMessages.Clear();

        string reason = $"{args.ReplyCode}:{args.ReplyText} (Exchange={args.Exchange}, RoutingKey={args.RoutingKey})";
        if (!string.IsNullOrWhiteSpace(args.BasicProperties?.MessageId))
        {
            _returnedMessages[args.BasicProperties.MessageId] = reason;
        }

        if (args.BasicProperties?.Headers != null &&
            args.BasicProperties.Headers.TryGetValue("x-outbox-id", out var rawOutboxId) &&
            rawOutboxId != null)
        {
            _returnedMessages[$"outbox:{rawOutboxId}"] = reason;
        }

        return Task.CompletedTask;
    }

    private void AssertNotReturned(SagaOutboxRecord record)
    {
        string msgKey = record.SagaId.ToString("D");
        string outboxKey = $"outbox:{record.OutboxId}";

        if (_returnedMessages.TryRemove(msgKey, out string? reason) ||
            _returnedMessages.TryRemove(outboxKey, out reason))
        {
            throw new InvalidOperationException(
                $"RabbitMQ Basic.Return rejected mandatory publish for OutboxId={record.OutboxId}: {reason}");
        }
    }

    private async Task EnsureTopologyDeclaredAsync(IChannel channel, CancellationToken cancellationToken)
    {
        if (_topologyDeclared)
            return;

        await channel.ExchangeDeclareAsync(
            exchange: _options.DeadLetterExchangeName,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        await channel.QueueDeclareAsync(
            queue: _options.DeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        await channel.QueueBindAsync(
            queue: _options.DeadLetterQueueName,
            exchange: _options.DeadLetterExchangeName,
            routingKey: _options.DeadLetterRoutingKey,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!string.Equals(_options.DeadLetterRoutingKey, _options.DeadLetterQueueName, StringComparison.Ordinal))
        {
            await channel.QueueBindAsync(
                queue: _options.DeadLetterQueueName,
                exchange: _options.DeadLetterExchangeName,
                routingKey: _options.DeadLetterQueueName,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(_options.DefaultQueueName))
        {
            var queueArgs = new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = _options.DeadLetterExchangeName,
                ["x-dead-letter-routing-key"] = _options.DeadLetterRoutingKey
            };

            await channel.QueueDeclareAsync(
                queue: _options.DefaultQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArgs,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            await channel.QueueBindAsync(
                queue: _options.DefaultQueueName,
                exchange: _options.ExchangeName,
                routingKey: "#",
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        _topologyDeclared = true;
    }

    private async Task PublishToRabbitMqAsync(SagaOutboxRecord record, IChannel channel, CancellationToken cancellationToken)
    {
        if (_rabbitMqConnection == null)
            throw new InvalidOperationException("IRabbitMqConnection is not configured.");

        _returnedMessages.TryRemove(record.SagaId.ToString("D"), out _);
        _returnedMessages.TryRemove($"outbox:{record.OutboxId}", out _);

        if (_options.TryGetTypedPublisher(record.EventType, out var typedPublisher) && typedPublisher != null)
        {
            await typedPublisher(record, _rabbitMqConnection, channel, cancellationToken).ConfigureAwait(false);
            AssertNotReturned(record);
            return;
        }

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
            ["x-dead-letter-exchange"] = _options.DeadLetterExchangeName
        };
        string? traceId = ResolveTraceId();
        if (!string.IsNullOrWhiteSpace(traceId))
            headers["x-trace-id"] = traceId;
        string? correlationId = _telemetryObserver?.CurrentCorrelationId;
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
            exchange: _options.ExchangeName,
            routingKey: routingKey,
            mandatory: true,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        AssertNotReturned(record);
    }

    private async Task<bool> TryPublishToDlqAsync(
        SagaOutboxRecord record,
        IChannel? channel,
        CancellationToken cancellationToken)
    {
        try
        {
            if (_dlqPublishOverride != null)
            {
                return await _dlqPublishOverride(record, cancellationToken).ConfigureAwait(false);
            }

            if (channel == null || !channel.IsOpen)
                return false;

            string dlqMsgId = $"dlq-{record.SagaId:D}";
            _returnedMessages.TryRemove(dlqMsgId, out _);
            _returnedMessages.TryRemove($"outbox:{record.OutboxId}", out _);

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
            string? traceId = ResolveTraceId();
            if (!string.IsNullOrWhiteSpace(traceId))
                dlqHeaders["x-trace-id"] = traceId;
            string? correlationId = _telemetryObserver?.CurrentCorrelationId;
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
                exchange: _options.DeadLetterExchangeName,
                routingKey: _options.DeadLetterRoutingKey,
                mandatory: true,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (_returnedMessages.TryRemove(dlqMsgId, out _) ||
                _returnedMessages.TryRemove($"outbox:{record.OutboxId}", out _))
            {
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "Failed to publish OutboxId={OutboxId} to DLQ; keeping status PENDING_DLQ ({ErrorCode}).",
                record.OutboxId, (int)EErrorCode.BrokerUnavailable);
            return false;
        }
    }

    private async Task DrainPendingDlqAsync(IChannel? channel, CancellationToken cancellationToken)
    {
        if (_postgresFactory == null)
            return;

        if (_dlqPublishOverride == null && (channel == null || !channel.IsOpen))
            return;

        const string selectSql = """
            SELECT o.outbox_id, o.saga_id, o.entity_type, o.key_hash, o.entity_key,
                   o.pre_version, o.post_version, o.sequence_number, o.event_type,
                   o.payload_json::text AS payload_json, o.status, o.retry_count, o.created_at
            FROM public.saga_outbox o
            WHERE o.status = @status_pending_dlq
            ORDER BY o.outbox_id ASC
            LIMIT @batch_size
            FOR UPDATE OF o SKIP LOCKED;
            """;

        const string updateSql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                processed_at = CURRENT_TIMESTAMP,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        await _postgresFactory.ExecuteInTransactionAsync(async (conn, tx, ct) =>
        {
            var pendingDlqRows = new List<SagaOutboxRecord>();
            await using (var selectCmd = new NpgsqlCommand(selectSql, conn, tx))
            {
                selectCmd.Parameters.Add(new NpgsqlParameter("status_pending_dlq", NpgsqlDbType.Varchar)
                {
                    Value = ESagaOutboxStatus.PendingDlq.ToDbStatus()
                });
                selectCmd.Parameters.Add(new NpgsqlParameter("batch_size", NpgsqlDbType.Integer)
                {
                    Value = Math.Max(1, _options.BatchSize)
                });

                await using var reader = await selectCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    pendingDlqRows.Add(new SagaOutboxRecord
                    {
                        OutboxId = reader.GetInt64(0),
                        SagaId = reader.GetGuid(1),
                        EntityType = reader.IsDBNull(2) ? "unknown" : reader.GetString(2),
                        KeyHash = reader.GetInt64(3),
                        EntityKey = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                        PreVersion = reader.GetInt64(5),
                        PostVersion = reader.GetInt64(6),
                        SequenceNumber = reader.GetInt64(7),
                        EventType = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                        PayloadJson = reader.IsDBNull(9) ? "{}" : reader.GetString(9),
                        Status = reader.IsDBNull(10) ? ESagaOutboxStatus.PendingDlq.ToDbStatus() : reader.GetString(10),
                        RetryCount = reader.GetInt32(11),
                        CreatedAt = reader.IsDBNull(12) ? DateTime.UtcNow : reader.GetDateTime(12)
                    });
                }
            }

            for (int i = 0; i < pendingDlqRows.Count; i++)
            {
                var record = pendingDlqRows[i];
                if (await TryPublishToDlqAsync(record, channel, ct).ConfigureAwait(false))
                {
                    await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
                    updateCmd.Parameters.Add(new NpgsqlParameter("next_status", NpgsqlDbType.Varchar)
                    {
                        Value = ESagaOutboxStatus.DeadLetter.ToDbStatus()
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("retry_count", NpgsqlDbType.Integer)
                    {
                        Value = record.RetryCount
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("error_code", NpgsqlDbType.Integer)
                    {
                        Value = (int)EErrorCode.OutboxRelayMaxRetriesExceeded
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("last_error", NpgsqlDbType.Text)
                    {
                        Value = TruncateError("Drained from PENDING_DLQ to RabbitMQ DLQ.")
                    });
                    updateCmd.Parameters.Add(new NpgsqlParameter("outbox_id", NpgsqlDbType.Bigint)
                    {
                        Value = record.OutboxId
                    });
                    await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<SagaOutboxRecord>> ClaimPendingBatchAsync(CancellationToken cancellationToken)
    {
        if (_postgresFactory == null)
            return [];

        cancellationToken.ThrowIfCancellationRequested();

        const string claimSql = """
            WITH claimed AS (
                SELECT o.outbox_id
                FROM public.saga_outbox o
                WHERE o.status IN (@status_new, @status_failed)
                  AND NOT EXISTS (
                      SELECT 1
                      FROM public.saga_outbox p
                      WHERE p.entity_type = o.entity_type
                        AND p.key_hash = o.key_hash
                        AND p.outbox_id < o.outbox_id
                        AND p.status IN (@status_new, @status_processing, @status_failed, @status_pending_dlq)
                  )
                ORDER BY o.outbox_id ASC
                LIMIT @batch_size
                FOR UPDATE OF o SKIP LOCKED
            )
            UPDATE public.saga_outbox o
            SET status = @status_processing,
                updated_at = CURRENT_TIMESTAMP
            FROM claimed
            WHERE o.outbox_id = claimed.outbox_id
            RETURNING
                o.outbox_id,
                o.saga_id,
                o.entity_type,
                o.key_hash,
                o.entity_key,
                o.pre_version,
                o.post_version,
                o.sequence_number,
                o.event_type,
                o.payload_json::text AS payload_json,
                o.status,
                o.retry_count,
                o.created_at;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_failed", ESagaOutboxStatus.Failed.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_processing", ESagaOutboxStatus.Processing.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("status_pending_dlq", ESagaOutboxStatus.PendingDlq.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("batch_size", Math.Max(1, _options.BatchSize), NpgsqlDbType.Integer)
        };

        var command = new NpOnDbCommand(EDb.Postgres, claimSql, parameters);
        var txResults = await _postgresFactory.ExecuteWithTransaction([command]).ConfigureAwait(false);
        if (txResults == null || !txResults.TryGetValue(command, out var result))
            return [];

        using (result)
        {
            return MaterializeOutboxRows(result);
        }
    }

    private static List<SagaOutboxRecord> MaterializeOutboxRows(INpOnWrapperResult result)
    {
        if (!result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rawRows)
            return [];

        var records = new List<SagaOutboxRecord>(rawRows.Count);
        foreach (var row in rawRows)
        {
            if (row.Length < 13)
                continue;

            records.Add(new SagaOutboxRecord
            {
                OutboxId = Convert.ToInt64(row[0]),
                SagaId = row[1] is Guid g ? g : Guid.Parse(row[1]!.ToString()!),
                EntityType = row[2]?.ToString() ?? "unknown",
                KeyHash = Convert.ToInt64(row[3]),
                EntityKey = row[4]?.ToString() ?? string.Empty,
                PreVersion = Convert.ToInt64(row[5]),
                PostVersion = Convert.ToInt64(row[6]),
                SequenceNumber = Convert.ToInt64(row[7]),
                EventType = row[8]?.ToString() ?? string.Empty,
                PayloadJson = row[9]?.ToString() ?? "{}",
                Status = row[10]?.ToString() ?? ESagaOutboxStatus.Processing.ToDbStatus(),
                RetryCount = Convert.ToInt32(row[11]),
                CreatedAt = row[12] is DateTime dt ? dt : DateTime.UtcNow
            });
        }

        return records;
    }

    private async Task MarkPublishedAsync(long outboxId)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_published,
                published_at = CURRENT_TIMESTAMP,
                processed_at = CURRENT_TIMESTAMP,
                error_code = NULL,
                last_error = NULL,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_published", ESagaOutboxStatus.Published.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task MarkTransientFailureAsync(long outboxId, int nextRetryCount, string? errorMessage)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.Failed.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.OutboxRelayTransientFailure, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task MarkPendingDlqAsync(long outboxId, int nextRetryCount, string? errorMessage)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.PendingDlq.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.BrokerUnavailable, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task MarkDeadLetterAsync(long outboxId, int nextRetryCount, string? errorMessage)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @next_status,
                retry_count = @retry_count,
                error_code = @error_code,
                last_error = @last_error,
                processed_at = CURRENT_TIMESTAMP,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("next_status", ESagaOutboxStatus.DeadLetter.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("retry_count", nextRetryCount, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("error_code", (int)EErrorCode.OutboxRelayMaxRetriesExceeded, NpgsqlDbType.Integer),
            new NpOnDbCommandParam<NpgsqlDbType>("last_error", TruncateError(errorMessage), NpgsqlDbType.Text),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task ReleaseCausalFollowerAsync(long outboxId)
    {
        const string sql = """
            UPDATE public.saga_outbox
            SET status = @status_new,
                updated_at = CURRENT_TIMESTAMP
            WHERE outbox_id = @outbox_id;
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam<NpgsqlDbType>("status_new", ESagaOutboxStatus.New.ToDbStatus(), NpgsqlDbType.Varchar),
            new NpOnDbCommandParam<NpgsqlDbType>("outbox_id", outboxId, NpgsqlDbType.Bigint)
        };

        await ExecuteUpdateCommandAsync(sql, parameters).ConfigureAwait(false);
    }

    private async Task ExecuteUpdateCommandAsync(string sql, List<INpOnDbCommandParam> parameters)
    {
        if (_postgresFactory == null)
            return;

        var cmd = new NpOnDbCommand(EDb.Postgres, sql, parameters);
        var res = await _postgresFactory.ExecuteWithTransaction([cmd]).ConfigureAwait(false);
        if (res != null)
        {
            foreach (var r in res.Values)
                r?.Dispose();
        }
    }

    private async Task RecoverStaleClaimsIfDueAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastStaleRecoveryUtc).TotalSeconds < 30)
            return;

        _lastStaleRecoveryUtc = now;
        await RecoverStaleClaimsAsync(cancellationToken).ConfigureAwait(false);
    }

    private void LogThrottledBrokerWarning(Exception? ex = null)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastBrokerWarnUtc).TotalSeconds >= 30)
        {
            _lastBrokerWarnUtc = now;
            _logger?.LogWarning(ex,
                "SagaOutboxRelayWorker ({ErrorCode}): RabbitMQ channel unavailable; pending outbox rows remain buffered in PostgreSQL.",
                (int)EErrorCode.BrokerUnavailable);
        }
    }

    private string? ResolveTraceId()
    {
        string? traceId = _telemetryObserver?.CurrentTraceId;
        if (!string.IsNullOrWhiteSpace(traceId))
            return traceId;

        var activity = System.Diagnostics.Activity.Current;
        return activity != null && activity.TraceId != default ? activity.TraceId.ToString() : null;
    }

    private string ResolveCorrelationId(Guid sagaId)
    {
        string? correlationId = _telemetryObserver?.CurrentCorrelationId;
        return !string.IsNullOrWhiteSpace(correlationId) ? correlationId : sagaId.ToString("D");
    }

    private static string TruncateError(string? errorMessage) =>
        string.IsNullOrEmpty(errorMessage)
            ? string.Empty
            : (errorMessage.Length > 2000 ? errorMessage[..2000] : errorMessage);
}
