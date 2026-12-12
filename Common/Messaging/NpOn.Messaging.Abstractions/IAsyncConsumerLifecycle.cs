namespace Common.Extensions.NpOn.CommonGrpcContract;

/// <summary>
/// Lifecycle contract for asynchronous message broker consumers managed by hosted services.
/// </summary>
public interface IAsyncConsumerLifecycle
{
    /// <summary>
    /// Starts consuming messages from the underlying broker.
    /// </summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gracefully stops message consumption and releases active broker channels.
    /// </summary>
    Task StopAsync(CancellationToken cancellationToken = default);
}
