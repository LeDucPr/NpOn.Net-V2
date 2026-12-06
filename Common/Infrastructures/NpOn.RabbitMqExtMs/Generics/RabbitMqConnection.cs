using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using RabbitMQ.Client;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;

public class RabbitMqConnection : IRabbitMqConnection, IDisposable
{
    private static readonly int MaxPublishChannelPoolSize = Math.Max(Environment.ProcessorCount * 2, 16);

    private readonly IConnectionFactory _connectionFactory;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private readonly ConcurrentBag<IChannel> _publishChannelPool = new();
    private readonly ConcurrentDictionary<string, bool> _declaredQueues = new();
    private readonly ConcurrentDictionary<string, (RabbitMqQueueProperty Property, string RoutingKey, string ActualQueueName)> _registeredQueues = new();

    private IConnection? _connection;
    private IChannel? _channel;
    private readonly string _exchangeName;
    private readonly string _routingKey = string.Empty;
    private volatile bool _disposed;

    public RabbitMqConnection(string connectString, string exchangeName)
    {
        _connectionFactory = new ConnectionFactory
        {
            Uri = new Uri(connectString),
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
        _exchangeName = exchangeName;

        // Do not crash service startup if RabbitMQ is temporarily down; EnsureConnectedAsync will heal lazily.
        try
        {
            CreateConnection().GetAwaiter().GetResult();
        }
        catch
        {
            // Deferred to lazy EnsureConnectedAsync.
        }
    }

    public event Func<Task>? ReconnectedAsync;

    public bool IsConnected => !_disposed && _connection is { IsOpen: true } && _channel is { IsOpen: true };

    public IChannel Channel => _channel!;
    public string RoutingKey => _routingKey;
    public string ExchangeName => _exchangeName;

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

    private async Task CreateConnection()
    {
        await DrainPublishChannelPoolAsync().ConfigureAwait(false);
        _declaredQueues.Clear();

        if (_channel != null)
        {
            try { await _channel.DisposeAsync().ConfigureAwait(false); } catch { }
            _channel = null;
        }

        if (_connection != null)
        {
            try { await _connection.DisposeAsync().ConfigureAwait(false); } catch { }
            _connection = null;
        }

        _connection = await _connectionFactory.CreateConnectionAsync().ConfigureAwait(false);
        _channel = await _connection.CreateChannelAsync().ConfigureAwait(false);
    }

    private async Task DrainPublishChannelPoolAsync()
    {
        while (_publishChannelPool.TryTake(out var pooledChannel))
        {
            try { await pooledChannel.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    public async Task<bool> EnsureConnectedAsync()
    {
        if (IsConnected)
            return true;
        if (_disposed)
            return false;

        bool reconnected = false;
        await _connectionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsConnected)
                return true;
            if (_disposed)
                return false;

            await CreateConnection().ConfigureAwait(false);
            foreach (var kvp in _registeredQueues)
            {
                var entry = kvp.Value;
                await DeclareAndBindQueueInternalAsync(entry.Property, entry.ActualQueueName, entry.RoutingKey,
                    isCreateNewExchangeWhenExisted: false).ConfigureAwait(false);
                _declaredQueues[kvp.Key] = true;
            }

            reconnected = IsConnected;
        }
        catch
        {
            return false;
        }
        finally
        {
            _connectionLock.Release();
        }

        if (reconnected)
        {
            await NotifyReconnectedAsync().ConfigureAwait(false);
        }

        return reconnected;
    }

    public async Task<IChannel> RentPublishChannelAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsConnected)
        {
            bool connected = await EnsureConnectedAsync().ConfigureAwait(false);
            if (!connected)
                throw new InvalidOperationException("RabbitMQ connection is not established.");
        }

        while (_publishChannelPool.TryTake(out var pooled))
        {
            if (pooled.IsOpen)
                return pooled;

            try { await pooled.DisposeAsync().ConfigureAwait(false); } catch { }
        }

        var conn = _connection ?? throw new InvalidOperationException("RabbitMQ connection is not established.");
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        return await conn.CreateChannelAsync(options, cancellationToken).ConfigureAwait(false);
    }

    public void ReturnPublishChannel(IChannel channel)
    {
        if (channel == null)
            return;

        if (!_disposed && channel.IsOpen && _publishChannelPool.Count < MaxPublishChannelPoolSize)
        {
            _publishChannelPool.Add(channel);
            return;
        }

        try { channel.Dispose(); } catch { }
    }

    public async Task<IChannel> CreateConsumerChannelAsync(ushort consumerDispatchConcurrency = 1,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsConnected)
        {
            bool connected = await EnsureConnectedAsync().ConfigureAwait(false);
            if (!connected)
                throw new InvalidOperationException("RabbitMQ connection is not established.");
        }

        var conn = _connection ?? throw new InvalidOperationException("RabbitMQ connection is not established.");
        ushort concurrency = consumerDispatchConcurrency == 0 ? (ushort)1 : consumerDispatchConcurrency;
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: false,
            publisherConfirmationTrackingEnabled: false,
            consumerDispatchConcurrency: concurrency);
        return await conn.CreateChannelAsync(options, cancellationToken).ConfigureAwait(false);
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

    public async Task<string> AddDefaultQueue(string exchangeName, string queueName,
        bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
        string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
    {
        RabbitMqQueueProperty newQueueProperty = BuildDefaultQueueProperty(exchangeName, queueName, exchangeType);
        var actualQueueName = newQueueProperty.RoutingKey;
        var actualRoutingKey = string.IsNullOrEmpty(topicRoutingKey) ? actualQueueName : topicRoutingKey;
        var dictKey = BuildQueueCacheKey(exchangeName, queueName, actualRoutingKey);

        // Lock-free fast-path: queue already declared on the active connection
        if (!isCreateNewExchangeWhenExisted &&
            !isCreateNewQueueWhenExisted &&
            IsConnected &&
            _declaredQueues.ContainsKey(dictKey))
        {
            return actualQueueName;
        }

        bool createdNewConnection = false;
        await _connectionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsConnected)
            {
                await CreateConnection().ConfigureAwait(false);
                createdNewConnection = IsConnected;
                if (createdNewConnection)
                {
                    foreach (var kvp in _registeredQueues)
                    {
                        var entry = kvp.Value;
                        await DeclareAndBindQueueInternalAsync(entry.Property, entry.ActualQueueName, entry.RoutingKey,
                            isCreateNewExchangeWhenExisted: false).ConfigureAwait(false);
                        _declaredQueues[kvp.Key] = true;
                    }
                }
            }

            if (!_declaredQueues.ContainsKey(dictKey) || isCreateNewQueueWhenExisted || isCreateNewExchangeWhenExisted)
            {
                await DeclareAndBindQueueInternalAsync(
                    newQueueProperty, actualQueueName, actualRoutingKey, isCreateNewExchangeWhenExisted)
                    .ConfigureAwait(false);
                _registeredQueues[dictKey] = (newQueueProperty, actualRoutingKey, actualQueueName);
                _declaredQueues[dictKey] = true;
            }
        }
        finally
        {
            _connectionLock.Release();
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
        bool isCreateNewExchangeWhenExisted)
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
                autoDelete: false).ConfigureAwait(false);

            await _channel.QueueDeclareAsync(
                queue: dlqName,
                durable: true,
                exclusive: false,
                autoDelete: false).ConfigureAwait(false);

            await _channel.QueueBindAsync(
                queue: dlqName,
                exchange: dlxExchange,
                routingKey: dlqName).ConfigureAwait(false);
        }

        try
        {
            await using var tempChannel = await _connection.CreateChannelAsync().ConfigureAwait(false);
            await tempChannel.ExchangeDeclareAsync(
                exchange: newQueueProperty.ExchangeName,
                type: newQueueProperty.ExchangeType.GetDisplayName(),
                durable: newQueueProperty.Durable,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null).ConfigureAwait(false);
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 406)
        {
            if (isCreateNewExchangeWhenExisted)
                recreateRequired = true;
            else
                skipMainChannelDeclare = true;
        }

        if (recreateRequired)
        {
            await using var tempChannel = await _connection.CreateChannelAsync().ConfigureAwait(false);
            await tempChannel.ExchangeDeleteAsync(newQueueProperty.ExchangeName).ConfigureAwait(false);
            await tempChannel.ExchangeDeclareAsync(
                exchange: newQueueProperty.ExchangeName,
                type: newQueueProperty.ExchangeType.GetDisplayName(),
                durable: newQueueProperty.Durable,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null).ConfigureAwait(false);
        }

        if (!skipMainChannelDeclare)
        {
            await _channel.ExchangeDeclareAsync(
                exchange: newQueueProperty.ExchangeName,
                type: newQueueProperty.ExchangeType.GetDisplayName(),
                durable: newQueueProperty.Durable,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null).ConfigureAwait(false);
        }

        try
        {
            await using var probeChannel = await _connection.CreateChannelAsync().ConfigureAwait(false);
            await probeChannel.QueueDeclareAsync(
                queue: actualQueueName,
                durable: newQueueProperty.Durable,
                exclusive: newQueueProperty.Exclusive,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: queueArgs).ConfigureAwait(false);
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 406)
        {
            // Existing legacy queue without DLX arguments: fall back to passive/no-arg declare so we don't break live brokers
            await _channel.QueueDeclareAsync(
                queue: actualQueueName,
                durable: newQueueProperty.Durable,
                exclusive: newQueueProperty.Exclusive,
                autoDelete: newQueueProperty.AutoDelete,
                arguments: null).ConfigureAwait(false);
        }

        await _channel.QueueBindAsync(
            queue: actualQueueName,
            exchange: newQueueProperty.ExchangeName,
            routingKey: actualRoutingKey).ConfigureAwait(false);
    }

    public async Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
        bool isCreateNewQueueWhenExisted = false)
    {
        ArgumentNullException.ThrowIfNull(property);

        string actualQueueName = property.RoutingKey;
        string dictKey = BuildQueueCacheKey(property.ExchangeName, property.QueueName, actualQueueName);

        if (!isCreateNewExchangeWhenExisted &&
            !isCreateNewQueueWhenExisted &&
            IsConnected &&
            _declaredQueues.ContainsKey(dictKey))
        {
            return;
        }

        await _connectionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsConnected)
            {
                await CreateConnection().ConfigureAwait(false);
            }

            if (_channel == null)
                return;

            if (!_declaredQueues.ContainsKey(dictKey) || isCreateNewExchangeWhenExisted || isCreateNewQueueWhenExisted)
            {
                await DeclareAndBindQueueInternalAsync(
                    property, actualQueueName, actualQueueName, isCreateNewExchangeWhenExisted).ConfigureAwait(false);
                _registeredQueues[dictKey] = (property, actualQueueName, actualQueueName);
                _declaredQueues[dictKey] = true;
            }
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (disposing)
        {
            try
            {
                DrainPublishChannelPoolAsync().GetAwaiter().GetResult();
                _channel?.CloseAsync().GetAwaiter().GetResult();
                _connection?.CloseAsync().GetAwaiter().GetResult();
                _channel?.Dispose();
                _connection?.Dispose();
            }
            catch
            {
                /* disposed */
            }
            finally
            {
                _connectionLock.Dispose();
            }
        }
    }
}
