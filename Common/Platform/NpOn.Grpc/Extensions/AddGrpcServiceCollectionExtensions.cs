using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core.Interceptors;
using Grpc.Net.Client.Balancer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ProtoBuf.Grpc.Server;

namespace Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;

/// <summary>
/// Dependency injection extensions for configuring NpOn gRPC server and load-balanced client infrastructure.
/// </summary>
public static class AddGrpcServiceCollectionExtensions
{
    /// <summary>
    /// Registers Code-First gRPC services, Code-First gRPC reflection, safe DNS load-balancing refresh intervals,
    /// and HTTP/2 transport settings, returning a fluent <see cref="INpOnGrpcBuilder"/>.
    /// </summary>
    public static INpOnGrpcBuilder AddNpOnGrpc(
        this IServiceCollection services,
        Action<NpOnGrpcOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        int configuredDnsSeconds = EApplicationConfiguration.DnsRefreshInterval.GetAppSettingConfig().AsDefaultInt();
        var options = new NpOnGrpcOptions
        {
            MaxMessageSizeBytes = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes(),
            DnsRefreshSeconds = configuredDnsSeconds > 0
                ? configuredDnsSeconds
                : NpOnGrpcOptions.DefaultDnsRefreshSeconds,
            EnableUnencryptedHttp2 = EApplicationConfiguration.IsUseEnableUnencryptedMode.GetAppSettingConfig().AsDefaultBool(),
            EnableCodeFirstReflection = true
        };
        configure?.Invoke(options);

        int safeMessageSize = options.MaxMessageSizeBytes > 0
            ? options.MaxMessageSizeBytes
            : InterServiceAuthConfigHelper.DefaultGrpcMaxMessageSizeBytes;
        int safeDnsRefreshSeconds = options.DnsRefreshSeconds > 0
            ? options.DnsRefreshSeconds
            : NpOnGrpcOptions.DefaultDnsRefreshSeconds;

        if (options.EnableCodeFirstReflection)
        {
            services.AddCodeFirstGrpcReflection();
        }

        services.AddCodeFirstGrpc(config =>
        {
            config.ResponseCompressionLevel = System.IO.Compression.CompressionLevel.NoCompression;
            config.MaxReceiveMessageSize = safeMessageSize;
            config.MaxSendMessageSize = safeMessageSize;
        });

        if (options.EnableUnencryptedHttp2)
        {
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        }

        services.TryAddSingleton<ResolverFactory>(
            new DnsResolverFactory(refreshInterval: TimeSpan.FromSeconds(safeDnsRefreshSeconds)));

        services.AddGrpc(grpcOptions =>
        {
            grpcOptions.MaxReceiveMessageSize = safeMessageSize;
            grpcOptions.MaxSendMessageSize = safeMessageSize;
        });

        return new NpOnGrpcBuilder(services);
    }

    /// <summary>
    /// Compatibility wrapper delegating to <see cref="AddNpOnGrpc"/>.
    /// </summary>
    public static IServiceCollection AddGrpcDefaultMode(this IServiceCollection services)
    {
        services.AddNpOnGrpc();
        return services;
    }

    public static IServiceCollection AddGrpcServerInterceptor<TInterceptor>(this IServiceCollection services)
        where TInterceptor : Interceptor
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<TInterceptor>();
        return services;
    }
}
