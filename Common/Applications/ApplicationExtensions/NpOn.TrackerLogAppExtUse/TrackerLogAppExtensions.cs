using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NpOn.CommonGrpcCall;
using NpOn.Protos.Tracker.V1;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Dependency injection and middleware pipeline extensions for the fire-and-forget Tracker telemetry pipeline.
/// </summary>
public static class TrackerLogAppExtensions
{
    /// <summary>
    /// Registers the 3-partition bounded channel publisher, background batch flusher,
    /// gRPC telemetry interceptor, and TrackerLogProtoServiceClient (when TrackerServiceUrl is configured).
    /// </summary>
    public static IServiceCollection AddTrackerLogPipeline(
        this IServiceCollection services,
        Action<TrackerPipelineOptions>? configure = null)
    {
        var options = TrackerPipelineOptions.FromConfiguration();
        configure?.Invoke(options);

        services.TryAddSingleton(options);
        services.TryAddSingleton<TrackerLogChannelPublisher>();
        services.TryAddSingleton<ITrackerLogPublisher>(sp => sp.GetRequiredService<TrackerLogChannelPublisher>());
        services.AddHostedService<TrackerLogBackgroundFlusher>();

        services.TryAddTransient<TrackerGrpcLoggingInterceptor>();
        services.ConfigureAll<GrpcClientFactoryOptions>(clientOptions =>
        {
            clientOptions.InterceptorRegistrations.Add(new InterceptorRegistration(
                InterceptorScope.Client,
                sp => sp.GetRequiredService<TrackerGrpcLoggingInterceptor>()));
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
}
