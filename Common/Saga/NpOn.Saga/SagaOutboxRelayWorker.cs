using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonEnums;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public delegate Task SagaCustomOutboxPublishDelegate(
    SagaOutboxRecord record,
    ISagaOutboxTransport? transport,
    CancellationToken cancellationToken);

/// <summary>
/// Configuration options for <see cref="SagaOutboxRelayWorker"/>.
/// </summary>
public sealed class SagaOutboxRelayOptions
{
    private readonly ConcurrentDictionary<string, SagaCustomOutboxPublishDelegate> _customPublishers =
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
    /// Registers a transport-aware custom publisher delegate for <paramref name="eventTypeName"/>.
    /// Used by broker packages (e.g. <c>NpOn.Saga.RabbitMq</c>) to register typed Protobuf event publishers.
    /// </summary>
    public SagaOutboxRelayOptions RegisterCustomPublisher(
        string eventTypeName,
        SagaCustomOutboxPublishDelegate publisher)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventTypeName);
        ArgumentNullException.ThrowIfNull(publisher);

        _customPublishers[eventTypeName.Trim()] = publisher;
        return this;
    }

    public bool TryGetCustomPublisher(string? eventType, out SagaCustomOutboxPublishDelegate? publisher)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            publisher = null;
            return false;
        }
        return _customPublishers.TryGetValue(eventType, out publisher);
    }
}

/// <summary>
/// Resilient Transactional Outbox Relay background worker decoupled from concrete DB and broker drivers
/// via <see cref="ISagaOutboxStore"/> and <see cref="ISagaOutboxTransport"/>.
/// Enforces per-<c>(entity_type, key_hash)</c> head-of-line causal ordering,
/// recovers stale <c>PROCESSING</c> claims (<see cref="EErrorCode.OutboxStaleClaimRecovered"/> = 531),
/// and preserves <c>saga_outbox(DEAD_LETTER) == DLQ</c> via <c>PENDING_DLQ</c> (<see cref="EErrorCode.BrokerUnavailable"/> = 516).
/// </summary>
public sealed class SagaOutboxRelayWorker : BackgroundService
{
    private const int MaxTrackedReturns = 10_000;

    private readonly ISagaOutboxStore? _outboxStore;
    private readonly ISagaOutboxTransport? _transport;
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
        ISagaOutboxStore? outboxStore = null,
        ISagaOutboxTransport? transport = null,
        SagaOutboxRelayOptions? options = null,
        ILogger<SagaOutboxRelayWorker>? logger = null,
        Func<SagaOutboxRecord, CancellationToken, Task>? publishOverride = null,
        Func<SagaOutboxRecord, CancellationToken, Task<bool>>? dlqPublishOverride = null,
        ISagaTelemetryObserver? telemetryObserver = null)
    {
        _outboxStore = outboxStore;
        _transport = transport;
        _options = options ?? new SagaOutboxRelayOptions();
        _logger = logger;
        _publishOverride = publishOverride;
        _dlqPublishOverride = dlqPublishOverride;
        _telemetryObserver = telemetryObserver;

        if (_transport != null)
        {
            _transport.MessageReturnedAsync += OnMessageReturnedAsync;
            _transport.ReconnectedAsync += OnConnectionReconnectedAsync;
        }
    }

    public override void Dispose()
    {
        if (_transport != null)
        {
            _transport.MessageReturnedAsync -= OnMessageReturnedAsync;
            _transport.ReconnectedAsync -= OnConnectionReconnectedAsync;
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

        if (_outboxStore == null)
        {
            _logger?.LogWarning("SagaOutboxRelayWorker has no ISagaOutboxStore registered; worker exiting.");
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
        if (_outboxStore == null)
            return 0;

        cancellationToken.ThrowIfCancellationRequested();
        int staleSeconds = Math.Max(1, _options.StaleProcessingRecoverySeconds);
        return await _outboxStore.RecoverStaleClaimsAsync(staleSeconds, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken = default)
    {
        if (_outboxStore == null)
            return 0;

        IAsyncDisposable? batchSession = null;
        if (_publishOverride == null)
        {
            if (_transport == null)
            {
                LogThrottledBrokerWarning();
                return 0;
            }

            try
            {
                batchSession = await _transport.BeginBatchSessionAsync(_options, cancellationToken).ConfigureAwait(false);
                if (!_topologyDeclared)
                {
                    await _transport.EnsureTopologyAsync(_options, cancellationToken).ConfigureAwait(false);
                    _topologyDeclared = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _topologyDeclared = false;
                if (batchSession != null)
                {
                    await batchSession.DisposeAsync().ConfigureAwait(false);
                }
                LogThrottledBrokerWarning(ex);
                return 0;
            }
        }

        try
        {
            // 1. Drain any PENDING_DLQ rows first so saga_outbox(DEAD_LETTER) == broker DLQ holds strictly.
            if (_dlqPublishOverride != null || _transport != null)
            {
                await _outboxStore.DrainPendingDlqAsync(
                    Math.Max(1, _options.BatchSize),
                    (record, ct) => TryPublishToDlqAsync(record, ct),
                    cancellationToken).ConfigureAwait(false);
            }

            // 2. Claim head-of-line causal batch.
            var claimedRecords = await _outboxStore
                .ClaimPendingBatchAsync(Math.Max(1, _options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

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
                    await _outboxStore.ReleaseCausalFollowerAsync(record.OutboxId, CancellationToken.None).ConfigureAwait(false);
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
                        await PublishViaTransportAsync(record, traceId, correlationId, cancellationToken).ConfigureAwait(false);
                    }

                    await _outboxStore.MarkPublishedAsync(record.OutboxId, CancellationToken.None).ConfigureAwait(false);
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
                    await _outboxStore.MarkTransientFailureAsync(
                        record.OutboxId,
                        record.RetryCount,
                        "Worker shutting down before publish completion.",
                        CancellationToken.None).ConfigureAwait(false);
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
                            ? $"Broker Basic.Return: {retReason} ({ex.Message})"
                            : (ex.GetType().Name.Contains("Publish", StringComparison.OrdinalIgnoreCase)
                                ? $"Broker Basic.Return ({ex.GetType().Name}): {ex.Message}"
                                : ex.Message);

                        await _outboxStore.MarkTransientFailureAsync(record.OutboxId, nextRetry, errMsg, CancellationToken.None)
                            .ConfigureAwait(false);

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
                        bool dlqAcked = await TryPublishToDlqAsync(record, cancellationToken).ConfigureAwait(false);
                        if (dlqAcked)
                        {
                            await _outboxStore.MarkDeadLetterAsync(record.OutboxId, nextRetry, ex.Message, CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            await _outboxStore.MarkPendingDlqAsync(record.OutboxId, nextRetry, ex.Message, CancellationToken.None)
                                .ConfigureAwait(false);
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
            if (batchSession != null)
            {
                await batchSession.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task PublishViaTransportAsync(
        SagaOutboxRecord record,
        string? traceId,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        if (_transport == null)
            throw new InvalidOperationException("ISagaOutboxTransport is not configured.");

        _returnedMessages.TryRemove(record.SagaId.ToString("D"), out _);
        _returnedMessages.TryRemove($"outbox:{record.OutboxId}", out _);

        if (_options.TryGetCustomPublisher(record.EventType, out var customPublisher) && customPublisher != null)
        {
            await customPublisher(record, _transport, cancellationToken).ConfigureAwait(false);
            AssertNotReturned(record);
            return;
        }

        await _transport.PublishAsync(record, _options, traceId, correlationId, cancellationToken).ConfigureAwait(false);
        AssertNotReturned(record);
    }

    private async Task<bool> TryPublishToDlqAsync(
        SagaOutboxRecord record,
        CancellationToken cancellationToken)
    {
        try
        {
            if (_dlqPublishOverride != null)
            {
                return await _dlqPublishOverride(record, cancellationToken).ConfigureAwait(false);
            }

            if (_transport == null)
                return false;

            string dlqMsgId = $"dlq-{record.SagaId:D}";
            _returnedMessages.TryRemove(dlqMsgId, out _);
            _returnedMessages.TryRemove($"outbox:{record.OutboxId}", out _);

            string? traceId = ResolveTraceId();
            string? correlationId = _telemetryObserver?.CurrentCorrelationId;
            bool published = await _transport
                .TryPublishToDlqAsync(record, _options, traceId, correlationId, cancellationToken)
                .ConfigureAwait(false);

            if (!published)
                return false;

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

    private Task OnConnectionReconnectedAsync()
    {
        _topologyDeclared = false;
        return Task.CompletedTask;
    }

    private Task OnMessageReturnedAsync(string? messageId, long? outboxId, string reason)
    {
        if (_returnedMessages.Count > MaxTrackedReturns)
            _returnedMessages.Clear();

        if (!string.IsNullOrWhiteSpace(messageId))
            _returnedMessages[messageId] = reason;

        if (outboxId.HasValue)
            _returnedMessages[$"outbox:{outboxId.Value}"] = reason;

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
                $"Broker Basic.Return rejected mandatory publish for OutboxId={record.OutboxId}: {reason}");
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
                "SagaOutboxRelayWorker ({ErrorCode}): Broker transport unavailable; pending outbox rows remain buffered in outbox store.",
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
}
