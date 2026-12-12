using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;

/// <summary>
/// Dependency injection extensions for multi-target ZeroMQ two-way clients and receiver handlers.
/// </summary>
public static class ZeroMqServiceMultiCollectionExtensions
{
    /// <summary>
    /// Registers the multi-client ZeroMQ factory and warms up target endpoint connections on startup.
    /// </summary>
    public static INpOnMessagingBuilder AddZeroMqMultiClients(
        this INpOnMessagingBuilder builder,
        EUrlConfiguration[] targetUrls)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(targetUrls);

        builder.Services.TryAddSingleton<IZeroMqTwoWayFactory, ZeroMqTwoWayFactory>();

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ZeroMqWarmupHostedService>(provider =>
            {
                var factory = provider.GetRequiredService<IZeroMqTwoWayFactory>();
                var logger = provider.GetService<ILogger<ZeroMqWarmupHostedService>>();
                return new ZeroMqWarmupHostedService(factory, targetUrls, logger);
            }));

        return builder;
    }

    /// <summary>
    /// Compatibility extension registering multi-client ZeroMQ warmup on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddZeroMqMultiClients(
        this IServiceCollection services,
        EUrlConfiguration[] targetUrls)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddZeroMqMultiClients(targetUrls);
        return services;
    }

    /// <summary>
    /// Registers ZeroMQ two-way receiver handler types on the fluent messaging builder.
    /// </summary>
    public static INpOnMessagingBuilder AddZeroMqReceiverHandlers(
        this INpOnMessagingBuilder builder,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ZeroMqServiceCollectionExtensions.RegisterTwoWayHandlers(builder.Services, handlerTypes);

        return builder;
    }

    /// <summary>
    /// Compatibility extension registering ZeroMQ two-way receiver handler types on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddZeroMqReceiverHandlers(
        this IServiceCollection services,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddZeroMqReceiverHandlers(handlerTypes);
        return services;
    }
}

/// <summary>
/// Hosted service that pre-connects ZeroMQ two-way clients to configured remote endpoints at startup.
/// </summary>
public class ZeroMqWarmupHostedService : IHostedService
{
    private readonly IZeroMqTwoWayFactory _factory;
    private readonly EUrlConfiguration[] _urlConfigs;
    private readonly ILogger<ZeroMqWarmupHostedService>? _logger;

    public ZeroMqWarmupHostedService(
        IZeroMqTwoWayFactory factory,
        EUrlConfiguration[] urlConfigs,
        ILogger<ZeroMqWarmupHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(urlConfigs);
        _factory = factory;
        _urlConfigs = urlConfigs;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_urlConfigs is not { Length: > 0 })
            return;

        foreach (var config in _urlConfigs)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            try
            {
                await _factory.CreateClientAsync(config).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "ZeroMQ warmup failed for endpoint configuration '{Config}'.", config);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
