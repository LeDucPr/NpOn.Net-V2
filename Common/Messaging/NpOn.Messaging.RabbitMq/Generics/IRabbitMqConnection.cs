using Common.Extensions.NpOn.CommonEnums;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;

/// <summary>
/// Shared resilient RabbitMQ connection abstraction supporting pooled publish channels and consumer channels.
/// </summary>
public interface IRabbitMqConnection : IAsyncDisposable
{
    IChannel Channel { get; }
    string RoutingKey { get; }
    string ExchangeName { get; }
    bool IsConnected => Channel is { IsOpen: true };
    event Func<Task>? ReconnectedAsync;
    event Func<BasicReturnEventArgs, Task>? MessageReturnedAsync
    {
        add { }
        remove { }
    }

    Task<bool> EnsureConnectedAsync() => Task.FromResult(IsConnected);

    Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken) => EnsureConnectedAsync();

    Task<IChannel> RentPublishChannelAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Channel);

    void ReturnPublishChannel(IChannel channel)
    {
    }

    ValueTask ReturnPublishChannelAsync(IChannel channel)
    {
        ReturnPublishChannel(channel);
        return ValueTask.CompletedTask;
    }

    Task<IChannel> CreateConsumerChannelAsync(ushort consumerDispatchConcurrency = 1,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Channel);

    Task<string> AddDefaultQueue(string exchangeName, string queueName,
        bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
        string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct);

    Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
        bool isCreateNewQueueWhenExisted = false);

    Task RegisterTopology(RabbitMqQueueProperty property, string? topicRoutingKey = null,
        bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false)
        => AddQueue(property, isCreateNewExchangeWhenExisted, isCreateNewQueueWhenExisted);

    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;
}
