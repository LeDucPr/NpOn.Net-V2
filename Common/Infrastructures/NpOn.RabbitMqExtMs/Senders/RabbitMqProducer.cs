using System.Threading.Channels;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;

public class RabbitMqProducer : IRabbitMqProducer, IDisposable
{
    private const int DefaultPublishChannelCapacity = 10_000;
    private const int MaxPublishAttempts = 2;

    private static readonly IWrapperCacheStore<Type, (string QueueName, string RoutingKey)> ComponentCache =
        new WrapperCacheStore<Type, (string QueueName, string RoutingKey)>();

    private readonly IRabbitMqConnection _rabbitMqConnection;
    private readonly ILogger<RabbitMqProducer>? _logger;
    private readonly Channel<(IRabbitMqEvent Event, bool IsCompress)> _publishQueue;
    private readonly Task _workerTask;
    private volatile bool _disposed;

    public RabbitMqProducer(
        IRabbitMqConnection rabbitMqConnection,
        ILogger<RabbitMqProducer>? logger = null)
    {
        _rabbitMqConnection = rabbitMqConnection ?? throw new ArgumentNullException(nameof(rabbitMqConnection));
        _logger = logger;

        _publishQueue = Channel.CreateBounded<(IRabbitMqEvent, bool)>(
            new BoundedChannelOptions(DefaultPublishChannelCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });

        _workerTask = Task.Run(DrainPublishQueueAsync);
    }

    public static BasicProperties CreatePublishProperties(IRabbitMqEvent @event)
    {
        if (@event.MessageId == Guid.Empty)
        {
            @event.MessageId = IndexerMode.CreateGuid();
        }

        return new BasicProperties
        {
            Persistent = true,
            MessageId = @event.MessageId.ToString("N")
        };
    }

    public void AddEvent(IRabbitMqEvent @event, bool isCompress = false)
    {
        if (_disposed || @event == null)
            return;

        if (!_publishQueue.Writer.TryWrite((@event, isCompress)))
        {
            _ = _publishQueue.Writer.WriteAsync((@event, isCompress));
        }
    }

    private async Task DrainPublishQueueAsync()
    {
        var reader = _publishQueue.Reader;
        try
        {
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var item))
                {
                    try
                    {
                        await PublishAsync(item.Event, item.IsCompress).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "RabbitMqProducer background publish failure.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "RabbitMqProducer drain loop terminated unexpectedly.");
        }
    }

    private async Task PublishAsync(IRabbitMqEvent @event, bool isCompress)
    {
        var eventType = @event.GetType();
        if (!eventType.IsGenericType ||
            eventType.GetGenericTypeDefinition() != typeof(RabbitMqEvent<>))
            return;

        var (queueName, routingKey) = ComponentCache.GetOrAdd(eventType, static t =>
        {
            var messageContentType = t.GetGenericArguments()[0];
            var componentType = typeof(RabbitMqComponent<>).MakeGenericType(messageContentType);
            dynamic component = Activator.CreateInstance(componentType)!;
            return ((string)component.QueueName, (string)component.RoutingKey);
        });

        var props = CreatePublishProperties(@event);
        var body = ProtoBufMode.ProtoBufSerialize(@event, isCompress);
        string exchangeName = _rabbitMqConnection.ExchangeName;

        for (int attempt = 1; attempt <= MaxPublishAttempts; attempt++)
        {
            IChannel? channel = null;
            try
            {
                // Lock-free fast-path inside RabbitMqConnection.AddDefaultQueue once queue is cached
                await _rabbitMqConnection.AddDefaultQueue(exchangeName, queueName).ConfigureAwait(false);

                channel = await _rabbitMqConnection.RentPublishChannelAsync().ConfigureAwait(false);
                if (channel == null || !channel.IsOpen)
                {
                    throw new InvalidOperationException("RabbitMQ publish channel is not open.");
                }

                await channel.BasicPublishAsync(
                    exchange: exchangeName,
                    routingKey: routingKey,
                    mandatory: true,
                    basicProperties: props,
                    body: body).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < MaxPublishAttempts)
            {
                _logger?.LogWarning(ex,
                    "RabbitMqProducer publish failed for queue '{QueueName}' on attempt {Attempt}, retrying once.",
                    queueName, attempt);
                await Task.Delay(200).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex,
                    "RabbitMqProducer publish failed permanently for queue '{QueueName}'. Event dropped cleanly without unhandled task crash.",
                    queueName);
                return;
            }
            finally
            {
                if (channel != null)
                {
                    await _rabbitMqConnection.ReturnPublishChannelAsync(channel).ConfigureAwait(false);
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _publishQueue.Writer.TryComplete();

        try
        {
            _workerTask.Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // Ignore drain timeout during teardown
        }
    }
}
