using Common.Extensions.NpOn.CommonGrpcContract;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Common.Applications.NpOn.CommonApplication.Services;

/// <summary>
/// A generic hosted service wrapper managing the lifecycle of any broker consumer
/// using an explicit <see cref="IServiceScopeFactory"/> instead of root <see cref="IServiceProvider"/>.
/// </summary>
/// <typeparam name="TConsumer">The type of the consumer to host.</typeparam>
public sealed class ConsumerHostedService<TConsumer>(IServiceScopeFactory scopeFactory)
    : IHostedService where TConsumer : class
{
    private AsyncServiceScope? _scope;
    private TConsumer? _consumer;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _scope = scopeFactory.CreateAsyncScope();
        _consumer = _scope.Value.ServiceProvider.GetRequiredService<TConsumer>();
        if (_consumer is IAsyncConsumerLifecycle asyncConsumer)
        {
            await asyncConsumer.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_consumer is IAsyncConsumerLifecycle asyncConsumer)
            {
                await asyncConsumer.StopAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (_scope.HasValue)
            {
                await _scope.Value.DisposeAsync().ConfigureAwait(false);
                _scope = null;
            }

            _consumer = null;
        }
    }
}
