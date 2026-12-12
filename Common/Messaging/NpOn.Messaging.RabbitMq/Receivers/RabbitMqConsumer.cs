using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;

public abstract class RabbitMqConsumer<T> : RabbitMqComponent<T>, IRabbitMqConsumer<T>, IAsyncDisposable, IDisposable
    where T : CommonMessageContent
{
    private const int MaxConsumerRetries = 5;
    private const int BaseRetryBackoffMs = 100;
    private const int MaxRetryBackoffMs = 5_000;
    private const int MaxTrackedDeliveryAttempts = 10_000;
    private const int BoundedAbortTimeoutMs = 500;

    private readonly ILogger<RabbitMqConsumer<T>>? _logger;
    private readonly IRabbitMqConnection _rabbitMqConnection;
    private readonly ushort _prefetchCount;
    private ERabbitMqResponseType _responseType = ERabbitMqResponseType.BasicAck;
    protected Func<T, Task>? Handler;
    private readonly bool _autoAck;
    private readonly bool _isExternalConnection;
    protected readonly ERabbitMqExchangeType _exchangeType;
    protected readonly string? _routeKey;
    private readonly ConcurrentDictionary<string, int> _deliveryAttempts = new();
    private readonly CancellationTokenSource _consumerCts = new();
    private readonly SemaphoreSlim _consumeLock = new(1, 1);
    private readonly AsyncLocal<bool> _inUseDefaultFlow = new();
    private IChannel? _subscribedChannel;
    private IChannel? _connectionChannelAtSubscribe;
    private long _reconnectEpoch;
    private long _subscribedEpoch = -1;
    private int _recoveryLoopRunning;
    private int _disposedInt;
    private volatile bool _disposed;

    public ERabbitMqResponseType ResponseType
    {
        get => _responseType;
        set => _responseType = value;
    }

    public static TimeSpan ComputeRetryBackoff(int attempt)
    {
        int clampedAttempt = Math.Clamp(attempt, 1, 10);
        int delayMs = BaseRetryBackoffMs * (1 << (clampedAttempt - 1));
        return TimeSpan.FromMilliseconds(Math.Min(delayMs, MaxRetryBackoffMs));
    }

    public RabbitMqConsumer(IRabbitMqConnection rabbitMqConnection, ILogger<RabbitMqConsumer<T>>? logger = null,
        bool autoAck = true, ushort prefetchCount = 20,
        ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct,
        string? routeKey = null)
    {
        _rabbitMqConnection = rabbitMqConnection;
        _isExternalConnection = true;
        _logger = logger;
        _autoAck = autoAck;
        _prefetchCount = prefetchCount == 0 ? (ushort)1 : prefetchCount;
        _exchangeType = exchangeType;
        _routeKey = routeKey;

        AddHandler();
        _rabbitMqConnection.ReconnectedAsync += OnConnectionReconnectedAsync;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || cancellationToken.IsCancellationRequested)
            return Task.CompletedTask;

        return StartConsumeWithRecoveryAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return;

        try { _consumerCts.Cancel(); } catch { }

        var ch = Interlocked.Exchange(ref _subscribedChannel, null);
        _connectionChannelAtSubscribe = null;
        if (ch != null)
        {
            try { ch.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
            await BoundedAbortChannelAsync(ch).ConfigureAwait(false);
        }
    }

    private async Task StartConsumeWithRecoveryAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await UseDefaultInternalAsync(isDecompress: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "RabbitMqConsumer<{Type}> failed initial consume startup; background reconnect loop armed.",
                typeof(T).Name);
            EnsureRecoveryLoopStarted();
        }
    }

    private async Task OnConnectionReconnectedAsync()
    {
        if (_disposed || _consumerCts.IsCancellationRequested)
            return;

        Interlocked.Increment(ref _reconnectEpoch);

        if (_inUseDefaultFlow.Value)
            return;

        try
        {
            await UseDefault().ConfigureAwait(false);
            _logger?.LogInformation("RabbitMqConsumer<{Type}> re-subscribed after RabbitMQ connection recovery.",
                typeof(T).Name);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "RabbitMqConsumer<{Type}> re-subscribe after reconnect failed; arming recovery loop.",
                typeof(T).Name);
            EnsureRecoveryLoopStarted();
        }
    }

    private Task OnSubscribedChannelShutdownAsync(object sender, ShutdownEventArgs args)
    {
        if (ReferenceEquals(sender, _subscribedChannel))
        {
            _subscribedChannel = null;
        }

        if (!_disposed && !_consumerCts.IsCancellationRequested)
        {
            _logger?.LogWarning(
                "RabbitMqConsumer<{Type}> active channel closed ({ReplyText}); arming re-subscribe recovery loop.",
                typeof(T).Name, args.ReplyText);
            EnsureRecoveryLoopStarted();
        }

        return Task.CompletedTask;
    }

    private void EnsureRecoveryLoopStarted()
    {
        if (_disposed || _consumerCts.IsCancellationRequested)
            return;
        if (Interlocked.CompareExchange(ref _recoveryLoopRunning, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!_consumerCts.IsCancellationRequested && !_disposed)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2), _consumerCts.Token).ConfigureAwait(false);
                        await UseDefault().ConfigureAwait(false);
                        _logger?.LogInformation("RabbitMqConsumer<{Type}> recovered subscription.", typeof(T).Name);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch
                    {
                        // Retry on next backoff tick.
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _recoveryLoopRunning, 0);
            }
        }, _consumerCts.Token);
    }

    public Task UseDefault(bool isDecompress = false)
        => UseDefaultInternalAsync(isDecompress, CancellationToken.None);

    private async Task UseDefaultInternalAsync(bool isDecompress, CancellationToken cancellationToken)
    {
        if (!IsEnableType || _disposed || cancellationToken.IsCancellationRequested)
            return;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_consumerCts.Token, cancellationToken);
        var effectiveToken = linkedCts.Token;

        // Ensure connection OUTSIDE _consumeLock so ReconnectedAsync -> OnConnectionReconnectedAsync -> UseDefault()
        // never re-entrantly deadlocks on _consumeLock.
        bool connected = await _rabbitMqConnection.EnsureConnectedAsync(effectiveToken).ConfigureAwait(false);
        if (_disposed || effectiveToken.IsCancellationRequested)
            return;
        if (!connected)
            throw new InvalidOperationException("RabbitMQ connection is not established.");

        bool lockTaken = false;
        bool prevInUseDefault = _inUseDefaultFlow.Value;
        try
        {
            await _consumeLock.WaitAsync(effectiveToken).ConfigureAwait(false);
            lockTaken = true;
            _inUseDefaultFlow.Value = true;

            if (_disposed || effectiveToken.IsCancellationRequested)
                return;

            var routingKey = await _rabbitMqConnection.AddDefaultQueue(
                _rabbitMqConnection.ExchangeName,
                QueueName,
                isCreateNewQueueWhenExisted: false,
                topicRoutingKey: _routeKey,
                exchangeType: _exchangeType).ConfigureAwait(false);

            long currentEpoch = Volatile.Read(ref _reconnectEpoch);
            IChannel? currentConnChannel = _rabbitMqConnection.Channel;
            if (_subscribedChannel is { IsOpen: true }
                && _subscribedEpoch == currentEpoch
                && ReferenceEquals(_connectionChannelAtSubscribe, currentConnChannel))
            {
                return;
            }

            if (_subscribedChannel != null)
            {
                var oldChannel = _subscribedChannel;
                _subscribedChannel = null;
                _connectionChannelAtSubscribe = null;
                try { oldChannel.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
                if (!ReferenceEquals(oldChannel, currentConnChannel))
                {
                    await BoundedAbortChannelAsync(oldChannel).ConfigureAwait(false);
                }
            }

            // Dedicated per-consumer IChannel with ConsumerDispatchConcurrency = _prefetchCount
            IChannel channel = await _rabbitMqConnection
                .CreateConsumerChannelAsync(_prefetchCount, effectiveToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException("RabbitMQ consumer channel unavailable.");

            try
            {
                channel.ChannelShutdownAsync += OnSubscribedChannelShutdownAsync;

                var consumer = new AsyncEventingBasicConsumer(channel);

                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: _prefetchCount,
                    global: false,
                    cancellationToken: effectiveToken).ConfigureAwait(false);

                consumer.ReceivedAsync += async (_, ea) =>
                {
                    byte[] body = ea.Body.ToArray();
                    await ProcessDeliveryAsync(channel, ea, body, isDecompress).ConfigureAwait(false);
                };

                await channel.BasicConsumeAsync(
                    queue: routingKey,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: effectiveToken).ConfigureAwait(false);

                if (_disposed || effectiveToken.IsCancellationRequested)
                {
                    try { channel.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
                    await BoundedAbortChannelAsync(channel).ConfigureAwait(false);
                    return;
                }

                _subscribedChannel = channel;
                _connectionChannelAtSubscribe = currentConnChannel;
                _subscribedEpoch = currentEpoch;
            }
            catch
            {
                try { channel.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
                await BoundedAbortChannelAsync(channel).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _inUseDefaultFlow.Value = prevInUseDefault;
            if (lockTaken)
            {
                try { _consumeLock.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private static async Task BoundedAbortChannelAsync(IChannel? channel)
    {
        if (channel == null)
            return;

        try
        {
            var abortTask = Task.Run(async () =>
            {
                using var abortCts = new CancellationTokenSource(BoundedAbortTimeoutMs);
                try
                {
                    await channel.AbortAsync(abortCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore abort errors on dropped channels.
                }

                try
                {
                    await channel.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors on dropped channels.
                }
            });

            await Task.WhenAny(abortTask, Task.Delay(BoundedAbortTimeoutMs)).ConfigureAwait(false);
        }
        catch
        {
            // Bounded abort must never throw.
        }
    }

    private async Task ProcessDeliveryAsync(IChannel channel, BasicDeliverEventArgs ea, byte[] body, bool isDecompress)
    {
        RabbitMqEvent<T>? fullEvent;
        try
        {
            fullEvent = ProtoBufMode.ProtoBufDeserialize<RabbitMqEvent<T>>(body, isDecompress);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Deserialize error: {Message}. Routing poison message to DLQ.", ex.Message);
            await SafeRejectAsync(channel, ea.DeliveryTag, requeue: false).ConfigureAwait(false);
            return;
        }

        if (Handler == null || fullEvent?.MessageContent == null)
        {
            _logger?.LogWarning("Invalid message (DeliveryTag: {DeliveryTag}) or no handler set. Rejecting to DLQ.", ea.DeliveryTag);
            await SafeRejectAsync(channel, ea.DeliveryTag, requeue: false).ConfigureAwait(false);
            return;
        }

        string attemptKey = !string.IsNullOrEmpty(ea.BasicProperties?.MessageId)
            ? ea.BasicProperties.MessageId!
            : Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(body));

        var deliveryMetadata = new RabbitMqDeliveryMetadata(
            MessageId: !string.IsNullOrWhiteSpace(ea.BasicProperties?.MessageId)
                ? ea.BasicProperties.MessageId
                : (fullEvent.MessageId != Guid.Empty ? fullEvent.MessageId.ToString("D") : attemptKey),
            EventType: fullEvent.EventType ?? ea.BasicProperties?.Type,
            BrokerHeaders: ea.BasicProperties?.Headers,
            EventHeaders: fullEvent.Headers);

        try
        {
            using (RabbitMqDeliveryContext.BeginScope(deliveryMetadata))
            {
                await Handler(fullEvent.MessageContent).ConfigureAwait(false);
            }
            _deliveryAttempts.TryRemove(attemptKey, out _);

            if (_autoAck)
            {
                await SafeAckAsync(channel, ea.DeliveryTag).ConfigureAwait(false);
            }
            else
            {
                switch (_responseType)
                {
                    case ERabbitMqResponseType.BasicAck:
                        await SafeAckAsync(channel, ea.DeliveryTag).ConfigureAwait(false);
                        break;
                    case ERabbitMqResponseType.BasicNack:
                        await SafeNackAsync(channel, ea.DeliveryTag, requeue: true).ConfigureAwait(false);
                        break;
                    case ERabbitMqResponseType.BasicReject:
                        await SafeRejectAsync(channel, ea.DeliveryTag, requeue: true).ConfigureAwait(false);
                        break;
                    default:
                        await SafeAckAsync(channel, ea.DeliveryTag).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            if (_deliveryAttempts.Count > MaxTrackedDeliveryAttempts)
            {
                _deliveryAttempts.Clear();
            }

            int attempts = _deliveryAttempts.AddOrUpdate(attemptKey, 1, (_, prev) => prev + 1);
            bool shouldRequeue = attempts < MaxConsumerRetries;
            _logger?.LogError(ex,
                "RabbitMqConsumer<{Type}> handler error (attempt {Attempt}/{MaxRetries}, requeue={Requeue}): {Message}",
                typeof(T).Name, attempts, MaxConsumerRetries, shouldRequeue, ex.Message);

            if (!shouldRequeue)
            {
                _deliveryAttempts.TryRemove(attemptKey, out _);
                // requeue: false routes the dead-lettered message to the configured x-dead-letter-exchange / DLQ
                await SafeRejectAsync(channel, ea.DeliveryTag, requeue: false).ConfigureAwait(false);
                return;
            }

            // Bounded exponential backoff before requeue to prevent zero-backoff tight-loop CPU/broker burn
            try
            {
                await Task.Delay(ComputeRetryBackoff(attempts), _consumerCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _deliveryAttempts.TryRemove(attemptKey, out _);
                return;
            }

            await SafeNackAsync(channel, ea.DeliveryTag, requeue: true).ConfigureAwait(false);
        }
    }

    private async Task SafeAckAsync(IChannel channel, ulong deliveryTag)
    {
        if (!channel.IsOpen) return;
        try { await channel.BasicAckAsync(deliveryTag, multiple: false).ConfigureAwait(false); }
        catch (Exception ex) { _logger?.LogDebug(ex, "SafeAckAsync skipped due to closed channel."); }
    }

    private async Task SafeNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        if (!channel.IsOpen) return;
        try { await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue).ConfigureAwait(false); }
        catch (Exception ex) { _logger?.LogDebug(ex, "SafeNackAsync skipped due to closed channel."); }
    }

    private async Task SafeRejectAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        if (!channel.IsOpen) return;
        try { await channel.BasicRejectAsync(deliveryTag, requeue: requeue).ConfigureAwait(false); }
        catch (Exception ex) { _logger?.LogDebug(ex, "SafeRejectAsync skipped due to closed channel."); }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) != 0)
            return;

        _disposed = true;
        _rabbitMqConnection.ReconnectedAsync -= OnConnectionReconnectedAsync;
        try { _consumerCts.Cancel(); } catch { }

        var ch = Interlocked.Exchange(ref _subscribedChannel, null);
        _connectionChannelAtSubscribe = null;
        if (ch != null)
        {
            try { ch.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
            await BoundedAbortChannelAsync(ch).ConfigureAwait(false);
        }

        _deliveryAttempts.Clear();
        try { _consumerCts.Dispose(); } catch { }
        try { _consumeLock.Dispose(); } catch { }

        if (!_isExternalConnection)
        {
            if (_rabbitMqConnection is IAsyncDisposable asyncDisposableConnection)
            {
                await asyncDisposableConnection.DisposeAsync().ConfigureAwait(false);
            }
            else if (_rabbitMqConnection is IDisposable disposableConnection)
            {
                disposableConnection.Dispose();
            }
        }

        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) != 0)
            return;

        _disposed = true;
        _rabbitMqConnection.ReconnectedAsync -= OnConnectionReconnectedAsync;
        try { _consumerCts.Cancel(); } catch { }

        var ch = Interlocked.Exchange(ref _subscribedChannel, null);
        _connectionChannelAtSubscribe = null;
        if (ch != null)
        {
            try { ch.ChannelShutdownAsync -= OnSubscribedChannelShutdownAsync; } catch { }
            _ = Task.Run(() => BoundedAbortChannelAsync(ch));
        }

        _deliveryAttempts.Clear();
        try { _consumerCts.Dispose(); } catch { }
        try { _consumeLock.Dispose(); } catch { }

        if (!_isExternalConnection && _rabbitMqConnection is IDisposable disposableConnection)
        {
            disposableConnection.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    public abstract void AddHandler();
}
