using Common.Extensions.NpOn.CommonGrpcContract;

namespace Common.Applications.NpOn.CommonApplication.Services;

/// <summary>
/// A generic hosted service wrapper to manage the lifecycle of any consumer.
/// This allows consumers to be registered as background services with the DI container,
/// ensuring they are created and started asynchronously when the application starts.
/// </summary>
/// <typeparam name="TConsumer">The type of the consumer to host.</typeparam>
public class ConsumerHostedService<TConsumer>(IServiceProvider serviceProvider) : IHostedService where TConsumer : class
{
    private TConsumer? _consumer;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _consumer = serviceProvider.GetRequiredService<TConsumer>();
        if (_consumer is IAsyncConsumerLifecycle asyncConsumer)
        {
            await asyncConsumer.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_consumer is IAsyncConsumerLifecycle asyncConsumer)
        {
            await asyncConsumer.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_consumer is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (_consumer is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}