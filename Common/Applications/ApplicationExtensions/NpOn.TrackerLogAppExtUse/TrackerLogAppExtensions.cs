using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.Saga;
using Grpc.AspNetCore.Server;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Tracker.V1;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Dependency injection and middleware pipeline extensions for the fire-and-forget Tracker telemetry pipeline.
/// Strictly enforces inward dependency boundaries (no MicroServices/* or DB driver leakage) and safe DI lifetimes.
/// </summary>
public static class TrackerLogAppExtensions
{
    /// <summary>
    /// Registers the 3-partition bounded channel publisher, NDJSON WAL fallback sink, per-service Prometheus metrics,
    /// background batch flusher with circuit breaker + WAL replay, client &amp; server gRPC telemetry interceptors,
    /// Saga telemetry observer port adapter, and TrackerLogProtoServiceClient.
    /// </summary>
    public static IServiceCollection AddTrackerLogPipeline(
        this IServiceCollection services,
        Action<TrackerPipelineOptions>? configure = null)
    {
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

        // Register interceptor for both outbound gRPC clients and inbound gRPC servers.
        // Lifetime safety: TrackerGrpcLoggingInterceptor depends only on Singletons (ITrackerLogPublisher,
        // ILogger<T>, IHttpContextAccessor, TrackerPipelineOptions, TrackerClientMetrics) — zero captive dependencies.
        services.TryAddSingleton<TrackerGrpcLoggingInterceptor>();
        services.ConfigureAll<GrpcClientFactoryOptions>(clientOptions =>
        {
            clientOptions.InterceptorRegistrations.Add(new Grpc.Net.ClientFactory.InterceptorRegistration(
                InterceptorScope.Client,
                sp => sp.GetRequiredService<TrackerGrpcLoggingInterceptor>()));
        });
        services.Configure<GrpcServiceOptions>(grpcOptions =>
        {
            grpcOptions.Interceptors.Add<TrackerGrpcLoggingInterceptor>();
        });

        bool hasTrackerClient = services.Any(
            d => d.ServiceType == typeof(TrackerLogProtoService.TrackerLogProtoServiceClient));
        if (!hasTrackerClient)
        {
            services.AddProtoConnectService<TrackerLogProtoService.TrackerLogProtoServiceClient>(
                EUrlConfiguration.TrackerServiceUrl);
        }

        return services;
    }

    /// <summary>
    /// Registers TrackerGatewayLoggingMiddleware into the HTTP request pipeline when enabled.
    /// </summary>
    public static IApplicationBuilder UseTrackerGatewayLogging(this IApplicationBuilder app)
    {
        var options = app.ApplicationServices.GetService<TrackerPipelineOptions>()
                      ?? TrackerPipelineOptions.FromConfiguration();

        if (!options.Enabled)
        {
            return app;
        }

        return app.UseMiddleware<TrackerGatewayLoggingMiddleware>();
    }

    /// <summary>
    /// Exposes per-service Prometheus metrics (npon_service_*) on /metrics without authentication.
    /// </summary>
    public static IEndpointRouteBuilder MapTrackerClientMetrics(this IEndpointRouteBuilder endpoints, string pattern = "/metrics")
    {
        endpoints.MapGet(pattern, (TrackerClientMetrics metrics) =>
                Results.Text(metrics.Collect(), "text/plain; version=0.0.4"))
            .AllowAnonymous();
        return endpoints;
    }
}
