using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;

public class RabbitMqConnection : IRabbitMqConnection, IAsyncDisposable, IDisposable
{
    private const int MinPublishChannelPoolSize = 16;
    private const int ConnectTimeoutMs = 1_500;
    private const int RequestedConnectionTimeoutMs = 1_000;
    private const int BoundedAbortTimeoutMs = 500;
    private const ushort PreconditionFailedReplyCode = 406;

    private static readonly int MaxPublishChannelPoolSize = Math.Max(Environment.ProcessorCount * 2, MinPublishChannelPoolSize);

    private readonly IConnectionFactory _connectionFactory;
    private readonly ILogger<RabbitMqConnection>? _logger;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private readonly object _connectCoalesceLock = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly ConcurrentBag<IChannel> _publishChannelPool = new();
    private readonly ConditionalWeakTable<IChannel, StrongBox<long>> _channelGenerations = new();
    private readonly ConcurrentDictionary<string, bool> _declaredQueues = new();
    private readonly ConcurrentDictionary<string, (RabbitMqQueueProperty Property, string RoutingKey, string ActualQueueName)> _registeredQueues = new();

    private IConnection? _connection;
    private IChannel? _channel;
    private Task<bool>? _inFlightConnectTask;
    private readonly string _exchangeName;
    private readonly string _routingKey = string.Empty;
    private int _pooledChannelCount;
    private int _inFlightPoolReturns;
    private long _connectionGeneration;
    private long _reconnectCount;
    private int _disposedInt;
    private volatile bool _disposed;

    private bool IsDisposed => _disposed || Volatile.Read(ref _disposedInt) != 0;

    public RabbitMqConnection(
        string connectString,
        string exchangeName,
        ILogger<RabbitMqConnection>? logger = null)
    {
        _logger = logger;
        _connectionFactory = new ConnectionFactory
        {
            Uri = new Uri(connectString),
            AutomaticRecoveryEnabled = false,
            TopologyRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromMilliseconds(RequestedConnectionTimeoutMs)
        };
        _exchangeName = exchangeName;

        // Non-blocking background warm-up; EnsureConnectedAsync will also heal lazily.
        _ = WarmUpConnectionAsync();
    }

    public event Func<Task>? ReconnectedAsync;
    public event Func<BasicReturnEventArgs, Task>? MessageReturnedAsync;

    public bool IsConnected => !IsDisposed && _connection is { IsOpen: true } && _channel is { IsOpen: true };

    public IChannel Channel => _channel!;
    public string RoutingKey => _routingKey;
    public string ExchangeName => _exchangeName;
    public long ReconnectCount => Volatile.Read(ref _reconnectCount);
    public int PooledChannelCount => Volatile.Read(ref _pooledChannelCount);
    public static int PublishChannelPoolCapacity => MaxPublishChannelPoolSize;

    public bool IsQueueCached(string exchangeName, string queueName, string? topicRoutingKey = null)
    {
        string actualQueueName = $"{exchangeName}.{queueName}";
        string actualRoutingKey = string.IsNullOrEmpty(topicRoutingKey) ? actualQueueName : topicRoutingKey;
        string dictKey = BuildQueueCacheKey(exchangeName, queueName, actualRoutingKey);
        return _declaredQueues.ContainsKey(dictKey);
    }

    public static string BuildQueueCacheKey(string exchangeName, string queueName, string actualRoutingKey)
    {
        var keys = new[] { exchangeName, queueName, actualRoutingKey }.Where(k => !string.IsNullOrEmpty(k));
        return string.Join("_", keys);
    }

    public static RabbitMqQueueProperty BuildDefaultQueueProperty(
        string exchangeName,
        string queueName,
        ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
    {
        string actualQueueName = $"{exchangeName}.{queueName}";
        string dlxExchange = $"{exchangeName}.dlx";
        string dlxRoutingKey = $"{actualQueueName}.dlq";

        return new RabbitMqQueueProperty
        {
            ExchangeName = exchangeName,
            QueueName = queueName,
            ExchangeType = exchangeType,
            Argument =
            [
                new RabbitMqQueuePropertyArgument
                {
                    Property = ERabbitMqQueuePropertyArgument.DeadLetterExchange,
                    Value = dlxExchange
                },
                new RabbitMqQueuePropertyArgument
                {
                    Property = ERabbitMqQueuePropertyArgument.DeadLetterRoutingKey,
                    Value = dlxRoutingKey
                }
            ]
        };
    }

    private async Task WarmUpConnectionAsync()
    {
        try
        {
            if (IsDisposed || _disposeCts.IsCancellationRequested)
                return;

            await EnsureConnectedAsync(_disposeCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "RabbitMqConnection background warm-up deferred; will retry lazily.");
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
                    // Ignore abort errors on stale/broken channels.
                }

                try
                {
                    await channel.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors on stale/broken channels.
                }
            });

            await Task.WhenAny(abortTask, Task.Delay(BoundedAbortTimeoutMs)).ConfigureAwait(false);
        }
        catch
        {
            // Bounded abort must never throw.
        }
    }

    private static async Task BoundedAbortConnectionAsync(IConnection? connection)
    {
        if (connection == null)
            return;

        try
        {
            var abortTask = Task.Run(async () =>
            {
                try
                {
                    await connection.AbortAsync(TimeSpan.FromMilliseconds(BoundedAbortTimeoutMs)).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore abort errors on stale/broken connections.
                }

                try
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors on stale/broken connections.
                }
            });

            await Task.WhenAny(abortTask, Task.Delay(BoundedAbortTimeoutMs)).ConfigureAwait(false);
        }
        catch
        {
            // Bounded abort must never throw.
        }
    }

    private static async Task SafeBoundedAbortChannelFireAndForgetAsync(IChannel? channel)
    {
        try
        {
            await BoundedAbortChannelAsync(channel).ConfigureAwait(false);
        }
        catch
        {
            // Prevent UnobservedTaskException.
        }
    }

    private async Task CreateConnectionAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _connectionGeneration);
        await DrainPublishChannelPoolAsync().ConfigureAwait(false);
        _declaredQueues.Clear();

        var oldChannel = Interlocked.Exchange(ref _channel, null);
        if (oldChannel != null)
        {
            await BoundedAbortChannelAsync(oldChannel).ConfigureAwait(false);
        }

        var oldConnection = Interlocked.Exchange(ref _connection, null);
        if (oldConnection != null)
        {
            await BoundedAbortConnectionAsync(oldConnection).ConfigureAwait(false);
        }

        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
        connectCts.CancelAfter(ConnectTimeoutMs);

        var newConnection = await _connectionFactory.CreateConnectionAsync(connectCts.Token).ConfigureAwait(false);
        IChannel? newChannel = null;
        try
        {
            newChannel = await newConnection.CreateChannelAsync(cancellationToken: connectCts.Token)
                .ConfigureAwait(false);

            if (IsDisposed)
                throw new ObjectDisposedException(nameof(RabbitMqConnection));

            _connection = newConnection;
            _channel = newChannel;
            if (IsDisposed)
            {
                Interlocked.Exchange(ref _channel, null);
                Interlocked.Exchange(ref _connection, null);
                throw new ObjectDisposedException(nameof(RabbitMqConnection));
            }

            Interlocked.Increment(ref _reconnectCount);
        }
        catch
        {
            await BoundedAbortChannelAsync(newChannel).ConfigureAwait(false);
            await BoundedAbortConnectionAsync(newConnection).ConfigureAwait(false);
            throw;
        }
    }

    private async Task WaitForInFlightPoolReturnsAsync()
    {
        if (Volatile.Read(ref _inFlightPoolReturns) == 0)
            return;

        var sw = Stopwatch.StartNew();
        while (Volatile.Read(ref _inFlightPoolReturns) > 0 && sw.ElapsedMilliseconds < BoundedAbortTimeoutMs)
        {
            await Task.Yield();
        }
    }

    private async Task DrainPublishChannelPoolAsync()
    {
        await WaitForInFlightPoolReturnsAsync().ConfigureAwait(false);

        while (_publishChannelPool.TryTake(out var pooledChannel))
        {
            Interlocked.Decrement(ref _pooledChannelCount);
            await BoundedAbortChannelAsync(pooledChannel).ConfigureAwait(false);
        }
    }

    public Task<bool> EnsureConnectedAsync()
        => EnsureConnectedAsync(CancellationToken.None);

    public async Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (IsConnected)
            return true;
        if (IsDisposed || cancellationToken.IsCancellationRequested)
            return false;

        Task<bool> connectTask;
        lock (_connectCoalesceLock)
        {
            if (IsConnected)
                return true;
            if (IsDisposed)
                return false;

            if (_inFlightConnectTask == null || _inFlightConnectTask.IsCompleted)
            {
                CancellationToken disposeToken;
                try
                {
                    disposeToken = _disposeCts.Token;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }

                _inFlightConnectTask = ExecuteConnectAttemptAsync(disposeToken);
            }

            connectTask = _inFlightConnectTask;
        }

        try
        {
            return await connectTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || IsDisposed)
        {
            return false;
        }
    }

    private async Task<bool> ExecuteConnectAttemptAsync(CancellationToken disposeToken)
    {
        bool reconnected = false;
        bool lockTaken = false;
        try
        {
            await _connectionLock.WaitAsync(disposeToken).ConfigureAwait(false);
            lockTaken = true;

            if (IsConnected)
                return true;
            if (IsDisposed)
                return false;

            await CreateConnectionAsync(disposeToken).ConfigureAwait(false);
            await ReplayRegisteredTopologyAsync(disposeToken).ConfigureAwait(false);

            reconnected = IsConnected;
        }
        catch
        {
            return false;
        }
        finally
        {
            lock (_connectCoalesceLock)
            {
                _inFlightConnectTask = null;
            }

            if (lockTaken)
            {
                try { _connectionLock.Release(); } catch (ObjectDisposedException) { }
            }
        }

        if (reconnected)
        {
            await NotifyReconnectedAsync().ConfigureAwait(false);
        }

        return reconnected;
    }

    private async Task ReplayRegisteredTopologyAsync(CancellationToken cancellationToken)
    {
        foreach (var kvp in _registeredQueues)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = kvp.Value;
            await DeclareAndBindQueueInternalAsync(entry.Property, entry.ActualQueueName, entry.RoutingKey,
                isCreateNewExchangeWhenExisted: false, cancellationToken).ConfigureAwait(false);
            _declaredQueues[kvp.Key] = true;
        }
    }

    public async Task<IChannel> RentPublishChannelAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (!IsConnected)
        {
            bool connected = await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            if (!connected)
                throw new InvalidOperationException("RabbitMQ connection is not established.");
        }

        while (_publishChannelPool.TryTake(out var pooled))
        {
            Interlocked.Decrement(ref _pooledChannelCount);
            if (!IsDisposed &&
                pooled.IsOpen &&
                (!_channelGenerations.TryGetValue(pooled, out var pooledGen) ||
                 pooledGen.Value == Volatile.Read(ref _connectionGeneration)))
            {
                return pooled;
            }

            await BoundedAbortChannelAsync(pooled).ConfigureAwait(false);
        }

        ObjectDisposedException.ThrowIf(IsDisposed, this);

        long connGen = Volatile.Read(ref _connectionGeneration);
        var conn = _connection ?? throw new InvalidOperationException("RabbitMQ connection is not established.");
        if (Volatile.Read(ref _connectionGeneration) != connGen)
        {
            connGen = Volatile.Read(ref _connectionGeneration);
            conn = _connection ?? throw new InvalidOperationException("RabbitMQ connection is not established.");
        }

        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        using var createCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
        var channel = await conn.CreateChannelAsync(options, createCts.Token).ConfigureAwait(false);

        if (IsDisposed || Volatile.Read(ref _connectionGeneration) != connGen)
        {
            await BoundedAbortChannelAsync(channel).ConfigureAwait(false);
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            throw new InvalidOperationException("RabbitMQ connection reconnected while creating publish channel.");
        }

        _channelGenerations.AddOrUpdate(channel, new StrongBox<long>(connGen));
        channel.BasicReturnAsync += OnChannelBasicReturnAsync;
        return channel;
    }

    private bool TryReturnChannelToPool(IChannel channel, out List<IChannel>? staleChannelsToAbort)
    {
        staleChannelsToAbort = null;
        Interlocked.Increment(ref _inFlightPoolReturns);
        try
        {
            long currentGen = Volatile.Read(ref _connectionGeneration);
            if (_channelGenerations.TryGetValue(channel, out var trackedGen) && trackedGen.Value != currentGen)
            {
                return false;
            }

            if (!IsDisposed && channel.IsOpen)
            {
                int count = Interlocked.Increment(ref _pooledChannelCount);
                if (count <= MaxPublishChannelPoolSize)
                {
                    _publishChannelPool.Add(channel);

                    // Re-check after Add to eliminate TOCTOU race with DisposeAsync / CreateConnectionAsync / close
                    if (IsDisposed || Volatile.Read(ref _connectionGeneration) != currentGen || !channel.IsOpen)
                    {
                        List<IChannel>? validToKeep = null;
                        while (_publishChannelPool.TryTake(out var taken))
                        {
                            Interlocked.Decrement(ref _pooledChannelCount);
                            bool takenStale = IsDisposed
                                              || Volatile.Read(ref _connectionGeneration) != currentGen
                                              || !taken.IsOpen
                                              || (_channelGenerations.TryGetValue(taken, out var tGen) && tGen.Value != currentGen);
                            if (takenStale)
                            {
                                staleChannelsToAbort ??= new List<IChannel>();
                                staleChannelsToAbort.Add(taken);
                            }
                            else
                            {
                                validToKeep ??= new List<IChannel>();
                                validToKeep.Add(taken);
                            }
                        }

                        if (validToKeep != null)
                        {
                            foreach (var validChannel in validToKeep)
                            {
                                if (!IsDisposed && Volatile.Read(ref _connectionGeneration) == currentGen && validChannel.IsOpen)
                                {
                                    int reCount = Interlocked.Increment(ref _pooledChannelCount);
                                    if (reCount <= MaxPublishChannelPoolSize &&
                                        !IsDisposed &&
                                        Volatile.Read(ref _connectionGeneration) == currentGen)
                                    {
                                        _publishChannelPool.Add(validChannel);
                                        continue;
                                    }

                                    Interlocked.Decrement(ref _pooledChannelCount);
                                }

                                staleChannelsToAbort ??= new List<IChannel>();
                                staleChannelsToAbort.Add(validChannel);
                            }
                        }
                    }

                    return true;
                }

                Interlocked.Decrement(ref _pooledChannelCount);
            }

            return false;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightPoolReturns);
        }
    }

    public async ValueTask ReturnPublishChannelAsync(IChannel channel)
    {
        if (channel == null)
            return;

        if (!TryReturnChannelToPool(channel, out var staleChannelsToAbort))
        {
            await BoundedAbortChannelAsync(channel).ConfigureAwait(false);
            return;
        }

        if (staleChannelsToAbort != null)
        {
            foreach (var stale in staleChannelsToAbort)
            {
                await BoundedAbortChannelAsync(stale).ConfigureAwait(false);
            }
        }
    }

    public void ReturnPublishChannel(IChannel channel)
    {
        if (channel == null)
            return;

        if (!TryReturnChannelToPool(channel, out var staleChannelsToAbort))
        {
            _ = SafeBoundedAbortChannelFireAndForgetAsync(channel);
            return;
        }

        if (staleChannelsToAbort != null)
        {
            foreach (var stale in staleChannelsToAbort)
            {
                _ = SafeBoundedAbortChannelFireAndForgetAsync(stale);
            }
        }
    }

    private async Task OnChannelBasicReturnAsync(object sender, BasicReturnEventArgs args)
    {
        _logger?.LogWarning(
            "RabbitMQ BasicReturn unroutable message: Exchange={Exchange}, RoutingKey={RoutingKey}, ReplyCode={ReplyCode}, ReplyText={ReplyText}, MessageId={MessageId}",
            args.Exchange, args.RoutingKey, args.ReplyCode, args.ReplyText, args.BasicProperties?.MessageId);

        var handlers = MessageReturnedAsync?.GetInvocationList();
        if (handlers == null)
            return;

        foreach (Func<BasicReturnEventArgs, Task> handler in handlers)
        {
            try
            {
                await handler(args).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "RabbitMQ MessageReturnedAsync handler threw an exception.");
            }
        }
    }

    public async Task<IChannel> CreateConsumerChannelAsync(ushort consumerDispatchConcurrency = 1,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (!IsConnected)
        {
            bool connected = await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            if (!connected)
                throw new InvalidOperationException("RabbitMQ connection is not established.");
        }

        var conn = _connection ?? throw new InvalidOperationException("RabbitMQ connection is not established.");
        ushort concurrency = consumerDispatchConcurrency == 0 ? (ushort)1 : consumerDispatchConcurrency;
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: false,
            publisherConfirmationTrackingEnabled: false,
            consumerDispatchConcurrency: concurrency);
        using var createCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
        return await conn.CreateChannelAsync(options, createCts.Token).ConfigureAwait(false);
    }

    private async Task NotifyReconnectedAsync()
    {
        var handlers = ReconnectedAsync?.GetInvocationList();
        if (handlers == null)
            return;

        foreach (Func<Task> handler in handlers)
        {
            try
            {
                await handler().ConfigureAwait(false);
            }
            catch
            {
                // Keep individual subscriber recovery errors from breaking sibling consumers.
            }
        }
    }

    public Task<string> AddDefaultQueue(string exchangeName, string queueName,
        bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
        string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
    {
        RabbitMqQueueProperty newQueueProperty = BuildDefaultQueueProperty(exchangeName, queueName, exchangeType);
        return AddOrDeclareQueueAsync(
            newQueueProperty,
            topicRoutingKey,
            isCreateNewExchangeWhenExisted,
            isCreateNewQueueWhenExisted);
    }

    public Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
        bool isCreateNewQueueWhenExisted = false)
    {
        return AddOrDeclareQueueAsync(
            property,
            topicRoutingKey: null,
            isCreateNewExchangeWhenExisted,
            isCreateNewQueueWhenExisted);
    }

    public Task RegisterTopology(RabbitMqQueueProperty property, string? topicRoutingKey = null,
        bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false)
    {
        return AddOrDeclareQueueAsync(
            property,
            topicRoutingKey,
            isCreateNewExchangeWhenExisted,
            isCreateNewQueueWhenExisted);
    }

    private async Task<string> AddOrDeclareQueueAsync(
        RabbitMqQueueProperty property,
        string? topicRoutingKey,
        bool isCreateNewExchangeWhenExisted,
        bool isCreateNewQueueWhenExisted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(property);
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        string actualQueueName = property.RoutingKey;
        string actualRoutingKey = string.IsNullOrEmpty(topicRoutingKey) ? actualQueueName : topicRoutingKey;
        string dictKey = BuildQueueCacheKey(property.ExchangeName, property.QueueName, actualRoutingKey);

        // Lock-free fast-path: queue already declared on the active connection
        if (!isCreateNewExchangeWhenExisted &&
            !isCreateNewQueueWhenExisted &&
            IsConnected &&
            _declaredQueues.ContainsKey(dictKey))
        {
            return actualQueueName;
        }

        bool createdNewConnection = false;
        bool lockTaken = false;
        try
        {
            await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lockTaken = true;

            if (!IsConnected)
            {
                await CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                createdNewConnection = IsConnected;
                if (createdNewConnection)
                {
                    await ReplayRegisteredTopologyAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            if (_channel == null)
                return actualQueueName;

            if (!_declaredQueues.ContainsKey(dictKey) || isCreateNewQueueWhenExisted || isCreateNewExchangeWhenExisted)
            {
                await DeclareAndBindQueueInternalAsync(
                    property, actualQueueName, actualRoutingKey, isCreateNewExchangeWhenExisted, cancellationToken)
                    .ConfigureAwait(false);
                _registeredQueues[dictKey] = (property, actualRoutingKey, actualQueueName);
                _declaredQueues[dictKey] = true;
            }
        }
        finally
        {
            if (lockTaken)
            {
                try { _connectionLock.Release(); } catch (ObjectDisposedException) { }
            }
        }

        if (createdNewConnection)
        {
            await NotifyReconnectedAsync().ConfigureAwait(false);
        }

        return actualQueueName;
    }

    private async Task DeclareAndBindQueueInternalAsync(
        RabbitMqQueueProperty newQueueProperty,
        string actualQueueName,
        string actualRoutingKey,
        bool isCreateNewExchangeWhenExisted,
        CancellationToken cancellationToken = default)
    {
        if (_connection == null || _channel == null)
            throw new InvalidOperationException("RabbitMQ connection is not established.");

        bool recreateRequired = false;
        bool skipMainChannelDeclare = false;

        // Declare Dead-Letter Exchange & Dead-Letter Queue if configured
        var queueArgs = newQueueProperty.DictArgument;
        if (queueArgs != null &&
            queueArgs.TryGetValue(ERabbitMqQueuePropertyArgument.DeadLetterExchange.GetDisplayName(), out var dlxObj) &&
            dlxObj is string dlxExchange &&
            !string.IsNullOrWhiteSpace(dlxExchange))
        {
            string dlqName = queueArgs.TryGetValue(ERabbitMqQueuePropertyArgument.DeadLetterRoutingKey.GetDisplayName(), out var dlqObj) &&
                             dlqObj is string dlqKey && !string.IsNullOrWhiteSpace(dlqKey)
                ? dlqKey
                : $"{actualQueueName}.dlq";

            await _channel.ExchangeDeclareAsync(
                exchange: dlxExchange,
                type: ERabbitMqExchangeType.Direct.GetDisplayName(),
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            await _channel.QueueDeclareAsync(
                queue: dlqName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            await _channel.QueueBindAsync(
                queue: dlqName,
                exchange: dlxExchange,
                routingKey: dlqName,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        IChannel? tempChannel = null;
        try
        {
            tempChannel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            await tempChannel.ExchangeDeclareAsync(
                exchange: newQueueProperty.ExchangeName,
                type: newQueueProperty.ExchangeType.GetDisplayName(),
                durable: newQueueProperty.Durable,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex)
            when (ex.ShutdownReason?.ReplyCode == PreconditionFailedReplyCode)
        {
            if (isCreateNewExchangeWhenExisted)
                recreateRequired = true;
            else
                skipMainChannelDeclare = true;
        }
        finally
        {
            await BoundedAbortChannelAsync(tempChannel).ConfigureAwait(false);
        }

        if (recreateRequired)
        {
            IChannel? recreateChannel = null;
            try
            {
                recreateChannel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                await recreateChannel.ExchangeDeleteAsync(newQueueProperty.ExchangeName, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                await recreateChannel.ExchangeDeclareAsync(
                    exchange: newQueueProperty.ExchangeName,
                    type: newQueueProperty.ExchangeType.GetDisplayName(),
                    durable: newQueueProperty.Durable,
                    autoDelete: newQueueProperty.AutoDelete,
                    arguments: null,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await BoundedAbortChannelAsync(recreateChannel).ConfigureAwait(false);
            }
        }

        if (!skipMainChannelDeclare)
        {
            await _channel.ExchangeDeclareAsync(
                exchange: newQueueProperty.ExchangeName,
                type: newQueueProperty.ExchangeType.GetDisplayName(),
                durable: newQueueProperty.Durable,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        IChannel? probeChannel = null;
        try
        {
            probeChannel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            await probeChannel.QueueDeclareAsync(
                queue: actualQueueName,
                durable: newQueueProperty.Durable,
                exclusive: newQueueProperty.Exclusive,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: queueArgs,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex)
            when (ex.ShutdownReason?.ReplyCode == PreconditionFailedReplyCode)
        {
            // Existing legacy queue without DLX arguments: fall back to passive/no-arg declare so we don't break live brokers
            await _channel.QueueDeclareAsync(
                queue: actualQueueName,
                durable: newQueueProperty.Durable,
                exclusive: newQueueProperty.Exclusive,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await BoundedAbortChannelAsync(probeChannel).ConfigureAwait(false);
        }

        await _channel.QueueBindAsync(
            queue: actualQueueName,
            exchange: newQueueProperty.ExchangeName,
            routingKey: actualRoutingKey,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) != 0)
            return;

        _disposed = true;
        try { _disposeCts.Cancel(); } catch { }

        await DrainPublishChannelPoolAsync().ConfigureAwait(false);

        var ch = Interlocked.Exchange(ref _channel, null);
        await BoundedAbortChannelAsync(ch).ConfigureAwait(false);

        var conn = Interlocked.Exchange(ref _connection, null);
        await BoundedAbortConnectionAsync(conn).ConfigureAwait(false);

        try { _disposeCts.Dispose(); } catch { }
        try { _connectionLock.Dispose(); } catch { }

        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) != 0)
            return;

        _disposed = true;
        if (disposing)
        {
            try { _disposeCts.Cancel(); } catch { }

            SpinWait.SpinUntil(() => Volatile.Read(ref _inFlightPoolReturns) == 0, TimeSpan.FromMilliseconds(50));

            var ch = Interlocked.Exchange(ref _channel, null);
            var conn = Interlocked.Exchange(ref _connection, null);
            var pooledChannels = new List<IChannel>();
            while (_publishChannelPool.TryTake(out var pooled))
            {
                Interlocked.Decrement(ref _pooledChannelCount);
                pooledChannels.Add(pooled);
            }

            _ = Task.Run(async () =>
            {
                foreach (var pooled in pooledChannels)
                    await BoundedAbortChannelAsync(pooled).ConfigureAwait(false);
                await BoundedAbortChannelAsync(ch).ConfigureAwait(false);
                await BoundedAbortConnectionAsync(conn).ConfigureAwait(false);
            });

            try { _disposeCts.Dispose(); } catch { }
            try { _connectionLock.Dispose(); } catch { }
        }
    }
}
