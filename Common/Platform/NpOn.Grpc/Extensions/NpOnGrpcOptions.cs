using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core.Interceptors;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;

/// <summary>
/// Options configuring gRPC server/client defaults for NpOn services.
/// </summary>
public sealed class NpOnGrpcOptions
{
    public const int DefaultDnsRefreshSeconds = 30;

    /// <summary>
    /// Gets or sets the maximum inbound and outbound gRPC message size in bytes.
    /// </summary>
    public int MaxMessageSizeBytes { get; set; } = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes();

    /// <summary>
    /// Gets or sets the DNS service discovery refresh interval in seconds (must be &gt; 0).
    /// </summary>
    public int DnsRefreshSeconds { get; set; } = DefaultDnsRefreshSeconds;

    /// <summary>
    /// Gets or sets whether unencrypted HTTP/2 client support is enabled for internal h2c communication.
    /// </summary>
    public bool EnableUnencryptedHttp2 { get; set; }

    /// <summary>
    /// Gets or sets whether protobuf-net.Grpc reflection endpoints are registered.
    /// </summary>
    public bool EnableCodeFirstReflection { get; set; } = true;
}

/// <summary>
/// Fluent builder for configuring gRPC transport and interceptors.
/// </summary>
public interface INpOnGrpcBuilder
{
    IServiceCollection Services { get; }
    INpOnGrpcBuilder WithServerInterceptor<TInterceptor>() where TInterceptor : Interceptor;
}

internal sealed class NpOnGrpcBuilder(IServiceCollection services) : INpOnGrpcBuilder
{
    public IServiceCollection Services { get; } = services;

    public INpOnGrpcBuilder WithServerInterceptor<TInterceptor>() where TInterceptor : Interceptor
    {
        Services.AddGrpcServerInterceptor<TInterceptor>();
        return this;
    }
}
