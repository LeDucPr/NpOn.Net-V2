namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Broker transport port used by <see cref="SagaOutboxRelayWorker"/> to declare topology,
/// publish outbox events, and route exhausted events to a dead-letter exchange/queue.
/// Implemented by broker packages such as <c>NpOn.Saga.RabbitMq</c>.
/// </summary>
public interface ISagaOutboxTransport
{
    /// <summary>
    /// Ensures required broker exchanges, queues, and bindings are declared before publishing.
    /// </summary>
    Task EnsureTopologyAsync(SagaOutboxRelayOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes an outbox record to the broker and awaits publisher confirmation.
    /// </summary>
    Task PublishAsync(
        SagaOutboxRecord record,
        SagaOutboxRelayOptions options,
        string? traceId,
        string? correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to publish an exhausted outbox record to the dead-letter destination.
    /// </summary>
    Task<bool> TryPublishToDlqAsync(
        SagaOutboxRecord record,
        SagaOutboxRelayOptions options,
        string? traceId,
        string? correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Optional batch session scope allowing transports to reuse a single pooled channel across a relay batch.
    /// </summary>
    Task<IAsyncDisposable?> BeginBatchSessionAsync(
        SagaOutboxRelayOptions options,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IAsyncDisposable?>(null);

    /// <summary>
    /// Raised when the broker rejects or returns an unroutable mandatory message (<c>(messageId, outboxId, reason)</c>).
    /// </summary>
    event Func<string?, long?, string, Task>? MessageReturnedAsync;

    /// <summary>
    /// Raised when the underlying broker connection reconnects so cached topology flags can be invalidated.
    /// </summary>
    event Func<Task>? ReconnectedAsync;
}
