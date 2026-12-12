using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;

/// <summary>
/// Configuration options for registering ZeroMQ two-way IPC/TCP messaging.
/// </summary>
public sealed class ZeroMqMessagingOptions
{
    public string? ConnectionString { get; set; }
    public Type[]? HandlerTypes { get; set; }
    public EUrlConfiguration[]? TargetClientUrls { get; set; }
}

/// <summary>
/// Dependency injection and fluent builder extensions for ZeroMQ two-way server/client messaging.
/// </summary>
public static class ZeroMqServiceCollectionExtensions
{
    private static bool TryResolveConnectionString(string? explicitConnectionString, out string? connectionString)
    {
        if (!string.IsNullOrWhiteSpace(explicitConnectionString))
        {
            connectionString = explicitConnectionString;
            return true;
        }

        int hostPort = EApplicationConfiguration.HostPort.GetAppSettingConfig().AsDefaultInt();
        if (hostPort <= 0)
        {
            connectionString = null;
            return false;
        }

        connectionString = ZeroMqIpcHelper.CombineConnectionStringIpc(hostPort);
        return true;
    }

    /// <summary>
    /// Registers ZeroMQ two-way server provider, handlers, and optional multi-client targets on the fluent builder.
    /// </summary>
    public static INpOnMessagingBuilder AddZeroMq(
        this INpOnMessagingBuilder builder,
        Action<ZeroMqMessagingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new ZeroMqMessagingOptions();
        configure?.Invoke(options);

        builder.AddZeroMqTwoWay(options.ConnectionString, options.HandlerTypes);

        if (options.TargetClientUrls is { Length: > 0 })
        {
            builder.AddZeroMqMultiClients(options.TargetClientUrls);
        }

        return builder;
    }

    /// <summary>
    /// Registers ZeroMQ two-way server provider and optional handler types on the fluent messaging builder.
    /// </summary>
    public static INpOnMessagingBuilder AddZeroMqTwoWay(
        this INpOnMessagingBuilder builder,
        string? connectionString = null,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (!TryResolveConnectionString(connectionString, out string? resolvedConnectionString))
        {
            return builder;
        }

        RegisterTwoWayHandlers(builder.Services, handlerTypes);

        builder.Services.TryAddSingleton<IZeroMqTwoWayProvider>(provider =>
        {
            var connectOption = new ZeroMqConnectOption();
            connectOption.SetConnectionString(resolvedConnectionString!);

            ZeroMqTwoWayProvider? factoryWrapper = new ZeroMqTwoWayProvider(connectOption);

            var handlers = provider.GetServices<BaseZeroMqTwoWayHandler>().ToArray();
            foreach (var handler in handlers)
            {
                factoryWrapper += handler;
            }

            return factoryWrapper!;
        });

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ZeroMqTwoWayWakeupService>());

        return builder;
    }

    /// <summary>
    /// Registers concrete <see cref="BaseZeroMqTwoWayHandler"/> implementations idempotently for both
    /// enumerable handler resolution and direct concrete-type resolution.
    /// </summary>
    internal static void RegisterTwoWayHandlers(IServiceCollection services, Type[]? handlerTypes)
    {
        if (handlerTypes == null)
            return;

        foreach (var type in handlerTypes)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!typeof(BaseZeroMqTwoWayHandler).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface)
            {
                throw new ArgumentException(
                    $"Handler type '{type.FullName}' must be a non-abstract subclass of {nameof(BaseZeroMqTwoWayHandler)}.",
                    nameof(handlerTypes));
            }

            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(BaseZeroMqTwoWayHandler), type));
            services.TryAddSingleton(
                type,
                provider => provider.GetServices<BaseZeroMqTwoWayHandler>().First(h => h.GetType() == type));
        }
    }

    /// <summary>
    /// Compatibility extension registering ZeroMQ two-way provider and handlers on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddZeroMqTwoWay(
        this IServiceCollection services,
        string? connectionString = null,
        params Type[]? handlerTypes)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddZeroMqTwoWay(connectionString, handlerTypes);
        return services;
    }
}

/// <summary>
/// Hosted wakeup service ensuring the singleton <see cref="IZeroMqTwoWayProvider"/> is built and torn down asynchronously.
/// </summary>
public class ZeroMqTwoWayWakeupService : IHostedService
{
    private readonly IZeroMqTwoWayProvider _provider;
    private readonly ILogger<ZeroMqTwoWayWakeupService>? _logger;

    public ZeroMqTwoWayWakeupService(
        IZeroMqTwoWayProvider provider,
        ILogger<ZeroMqTwoWayWakeupService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_provider is ZeroMqTwoWayProvider concreteProvider)
        {
            var (success, errorString) = await concreteProvider.BuildFactoryAsync(cancellationToken).ConfigureAwait(false);
            if (!success)
            {
                _logger?.LogError("Failed to build ZeroMQ TwoWay provider: {Error}", errorString);
            }
            return;
        }

        if (!_provider.BuildFactory(out string? fallbackError))
        {
            _logger?.LogError("Failed to build ZeroMQ TwoWay provider: {Error}", fallbackError);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_provider is ZeroMqTwoWayProvider concreteProvider)
        {
            await concreteProvider.DestroyInternalAsync().ConfigureAwait(false);
        }
    }
}
