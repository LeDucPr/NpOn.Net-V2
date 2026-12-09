namespace Common.Extensions.NpOn.CommonGrpcContract;

public interface IAsyncConsumerLifecycle
{
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}
