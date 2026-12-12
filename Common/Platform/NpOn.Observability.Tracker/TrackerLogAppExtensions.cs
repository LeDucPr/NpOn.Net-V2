using Common.Extensions.NpOn.Saga;
using Grpc.AspNetCore.Server;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Fluent builder for configuring NpOn observability and Tracker pipeline services.
/// </summary>
public interface INpOnTrackerBuilder
{
    IServiceCollection Services { get; }

    /// <summary>
    /// Registers an <see cref="ITrackerLogBatchShipper"/> adapter implementation for shipping telemetry batches to TrackerService.
    /// </summary>
    INpOnTrackerBuilder AddBatchShipper<TShipper>()
        where TShipper : class, ITrackerLogBatchShipper;
}

internal sealed class NpOnTrackerBuilder(IServiceCollection services) : INpOnTrackerBuilder
{
    public IServiceCollection Services { get; } = services;

    public INpOnTrackerBuilder AddBatchShipper<TShipper>()
        where TShipper : class, ITrackerLogBatchShipper
    {
        Services.TryAddTransient<ITrackerLogBatchShipper, TShipper>();
        return this;
    }
}

/// <summary>
/// Dependency injection and middleware pipeline extensions for the fire-and-forget Tracker telemetry pipeline.
/// Strictly enforces inward dependency boundaries (no MicroServices/* or DB driver leakage) and safe DI lifetimes.
/// </summary>
public static class TrackerLogAppExtensions
{
    /// <summary>
    /// Registers the 3-partition bounded channel publisher, NDJSON WAL fallback sink, per-service Prometheus metrics,
    /// background batch flusher with circuit breaker + WAL replay, client &amp; server gRPC telemetry interceptors,
    /// and Saga telemetry observer port adapter, returning a fluent <see cref="INpOnTrackerBuilder"/>.
    /// Services supply an <see cref="ITrackerLogBatchShipper"/> adapter (e.g., via <see cref="INpOnTrackerBuilder.AddBatchShipper{TShipper}"/> or TrackerServiceClientResolver)
    /// to ship batches over Code-First gRPC without creating reverse Common -&gt; MicroServices dependencies.
    /// </summary>
    public static INpOnTrackerBuilder AddNpOnTracker(
        this IServiceCollection services,
        Action<TrackerPipelineOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = TrackerPipelineOptions.FromConfiguration();
        configure?.Invoke(options);

        services.TryAddSingleton(options);
        services.TryAddSingleton<TrackerClientMetrics>();
        services.TryAddSingleton<ITelemetryFallbackSink, NdjsonWalFallbackSink>();
        services.TryAddSingleton<TrackerLogChannelPublisher>(sp => new TrackerLogChannelPublisher(
            metrics: sp.GetRequiredService<TrackerClientMetrics>()));
        services.TryAddSingleton<ITrackerLogPublisher>(sp => sp.GetRequiredService<TrackerLogChannelPublisher>());
        services.TryAddSingleton<ISagaTelemetryObserver, TrackerSagaTelemetryObserver>();
        services.AddHostedService<TrackerLogBackgroundFlusher>();

        services.TryAddSingleton<TrackerGrpcLoggingInterceptor>();
        services.PostConfigureAll<GrpcClientFactoryOptions>(clientOptions =>
        {
            string? boundTargetEndpoint = clientOptions.Address?.ToString();
            clientOptions.InterceptorRegistrations.Add(new Grpc.Net.ClientFactory.InterceptorRegistration(
                InterceptorScope.Client,
                sp =>
                {
                    var rootInterceptor = sp.GetRequiredService<TrackerGrpcLoggingInterceptor>();
                    return string.IsNullOrWhiteSpace(boundTargetEndpoint)
                        ? rootInterceptor
                        : rootInterceptor.ForOutboundTarget(boundTargetEndpoint);
                }));
        });
        services.Configure<GrpcServiceOptions>(grpcOptions =>
        {
            grpcOptions.Interceptors.Add<TrackerGrpcLoggingInterceptor>();
        });

        return new NpOnTrackerBuilder(services);
    }

    /// <summary>
    /// Compatibility wrapper delegating to <see cref="AddNpOnTracker"/>.
    /// </summary>
    public static IServiceCollection AddTrackerLogPipeline(
        this IServiceCollection services,
        Action<TrackerPipelineOptions>? configure = null)
    {
        services.AddNpOnTracker(configure);
        return services;
    }

    public static IApplicationBuilder UseTrackerGatewayLogging(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.ApplicationServices.GetService<TrackerPipelineOptions>()
                      ?? TrackerPipelineOptions.FromConfiguration();

        return !options.Enabled
            ? app
            : app.UseMiddleware<TrackerGatewayLoggingMiddleware>();
    }

    public static IEndpointRouteBuilder MapTrackerClientMetrics(
        this IEndpointRouteBuilder endpoints,
        string pattern = "/metrics")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(pattern, (TrackerClientMetrics metrics) =>
                Results.Text(metrics.Collect(), "text/plain; version=0.0.4"))
            .AllowAnonymous();
        return endpoints;
    }
}
