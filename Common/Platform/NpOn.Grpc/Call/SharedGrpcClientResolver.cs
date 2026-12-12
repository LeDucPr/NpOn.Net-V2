using System.Security.Cryptography.X509Certificates;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core;
using Grpc.Net.Client.Configuration;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ProtoBuf.Grpc.ClientFactory;

namespace NpOn.CommonGrpcCall;

/// <summary>
/// Base abstraction allowing downstream services to self-register load-balanced gRPC clients.
/// </summary>
public abstract class SharedGrpcClientResolver
{
    protected abstract Func<IServiceCollection, string, Task>? RegistrationAction { get; }

    public void SelfRegisterGrpcClientLoadBalancing(IServiceCollection services, string url)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddTransient<SharedGrpcInterceptor>();
        RegistrationAction?.Invoke(services, url);
    }
}

/// <summary>
/// Delegate-backed implementation of <see cref="SharedGrpcClientResolver"/> for inline client registration.
/// </summary>
public sealed class ActionGrpcClientResolver(Action<IServiceCollection, string> registerAction) : SharedGrpcClientResolver
{
    protected override Func<IServiceCollection, string, Task> RegistrationAction =>
        (services, url) =>
        {
            registerAction(services, url);
            return Task.CompletedTask;
        };
}

/// <summary>
/// Fluent and compatibility extensions for registering load-balanced Code-First and resilient gRPC clients.
/// </summary>
public static class SharedGrpcClientResolverExtensions
{
    /// <summary>
    /// Registers a Code-First protobuf-net.Grpc client resolved from <see cref="EUrlConfiguration"/>.
    /// </summary>
    public static IServiceCollection AddCodeFirstConnectService<TService>(
        this IServiceCollection services,
        EUrlConfiguration eUrlConfiguration)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddConnectService(
            new ActionGrpcClientResolver((s, url) => s.RegisterGrpcClientLoadBalancing<TService>(url)),
            null,
            eUrlConfiguration);
    }

    /// <summary>
    /// Registers one or more Code-First protobuf-net.Grpc clients resolved from <see cref="EUrlConfiguration"/>.
    /// </summary>
    public static IServiceCollection AddCodeFirstConnectService(
        this IServiceCollection services,
        EUrlConfiguration eUrlConfiguration,
        Action<IServiceCollection, string> registerClients)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registerClients);
        return services.AddConnectService(
            new ActionGrpcClientResolver(registerClients),
            null,
            eUrlConfiguration);
    }

    public static IServiceCollection AddConnectService(
        this IServiceCollection services,
        SharedGrpcClientResolver resolver,
        string? url = null,
        EUrlConfiguration? eUrlConfiguration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(resolver);

        if (string.IsNullOrWhiteSpace(url) && eUrlConfiguration != null)
        {
            url = ((EUrlConfiguration)eUrlConfiguration).GetAppSettingConfig().AsEmptyString();
        }

        if (!string.IsNullOrWhiteSpace(url))
            resolver.SelfRegisterGrpcClientLoadBalancing(services, url);

        return services;
    }

    public static IServiceCollection RegisterGrpcClientLoadBalancing<T>(
        this IServiceCollection services,
        string? url)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        if (string.IsNullOrWhiteSpace(url))
            return services;

        services.AddCodeFirstGrpcClient<T>((provider, options) => ConfigGrpcClientOptions(options, url, provider))
            .AddInterceptor(provider => CreateSharedGrpcInterceptor(provider, url));
        return services;
    }

    public static IServiceCollection RegisterGrpcClientLoadBalancing<T>(
        this IServiceCollection services,
        string? url,
        string? name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        if (string.IsNullOrWhiteSpace(url))
            return services;

        if (!string.IsNullOrWhiteSpace(name))
        {
            services.AddCodeFirstGrpcClient<T>(
                    name,
                    (provider, options) => ConfigGrpcClientOptions(options, url, provider))
                .AddInterceptor(provider => CreateSharedGrpcInterceptor(provider, url));
        }
        else
        {
            RegisterGrpcClientLoadBalancing<T>(services, url);
        }

        return services;
    }

    /// <summary>
    /// Registers a resilient, fault-tolerant gRPC client with per-client keyed <see cref="ResilientGrpcClientOptions"/>
    /// and factory-constructed interceptors (avoiding shared transient post-resolution mutation).
    /// </summary>
    public static IServiceCollection RegisterResilientGrpcClient<T>(
        this IServiceCollection services,
        string? url,
        Action<ResilientGrpcClientOptions>? configure = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new ResilientGrpcClientOptions();
        configure?.Invoke(options);

        if (string.IsNullOrWhiteSpace(url))
        {
            if (options.IsOptional)
                return services;

            throw new ArgumentException(
                $"gRPC service URL for '{typeof(T).Name}' must not be null or empty when IsOptional is false.");
        }

        string clientKey = typeof(T).FullName ?? typeof(T).Name;
        services.AddKeyedSingleton(clientKey, options);

        services.AddCodeFirstGrpcClient<T>((provider, clientOptions) => ConfigGrpcClientOptions(clientOptions, url, provider))
            .AddInterceptor(provider => new ResilientGrpcInterceptor(
                provider.GetRequiredService<ILogger<ResilientGrpcInterceptor>>(),
                provider.GetKeyedService<ResilientGrpcClientOptions>(clientKey) ?? options,
                url))
            .AddInterceptor(provider => CreateSharedGrpcInterceptor(provider, url));

        return services;
    }

    private static SharedGrpcInterceptor CreateSharedGrpcInterceptor(IServiceProvider provider, string url)
    {
        return new SharedGrpcInterceptor(
            provider.GetRequiredService<ILogger<GrpcInterceptorBase>>(),
            provider.GetRequiredService<GrpcHeaderConfig>(),
            provider.GetService<IHttpContextAccessor>(),
            host: url);
    }

    private static void ConfigGrpcClientOptions(
        GrpcClientFactoryOptions grpcClientFactoryOptions,
        string address,
        IServiceProvider serviceProvider)
    {
        if (!address.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;

        EInterServiceAuthMode authMode = InterServiceAuthConfigHelper.ResolveAuthMode();
        string effectiveAddress = ResolveEffectiveAddress(address, authMode);

        int keepAliveDelaySec = EApplicationConfiguration.KeepAlivePingDelaySeconds.GetAppSettingConfig().AsDefaultInt();
        int keepAliveTimeoutSec = EApplicationConfiguration.KeepAlivePingTimeoutSeconds.GetAppSettingConfig().AsDefaultInt();
        int maxMessageSizeBytes = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes();
        int timeoutSeconds = InterServiceAuthConfigHelper.GetGrpcTimeoutSeconds();
        int maxConnectionsPerServer = InterServiceAuthConfigHelper.GetGrpcMaxConnectionsPerServer();

        var socketsHttpHandler = new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
            EnableMultipleHttp2Connections = true,
            EnableMultipleHttp3Connections = authMode != EInterServiceAuthMode.ServiceMesh,
            MaxConnectionsPerServer = maxConnectionsPerServer,
            ConnectTimeout = TimeSpan.FromSeconds(
                Math.Min(timeoutSeconds, InterServiceAuthConfigHelper.DefaultGrpcConnectTimeoutSeconds))
        };

        if (keepAliveDelaySec > 0)
            socketsHttpHandler.KeepAlivePingDelay = TimeSpan.FromSeconds(keepAliveDelaySec);
        if (keepAliveTimeoutSec > 0)
            socketsHttpHandler.KeepAlivePingTimeout = TimeSpan.FromSeconds(keepAliveTimeoutSec);

        if (authMode == EInterServiceAuthMode.Mtls)
        {
            socketsHttpHandler.PooledConnectionLifetime = TimeSpan.FromMinutes(15);
            var certService = serviceProvider.GetService(typeof(IInterServiceCertificateService)) as IInterServiceCertificateService;
            var clientCert = certService?.GetClientCertificate();
            if (clientCert != null)
            {
                socketsHttpHandler.SslOptions.ClientCertificates = new X509CertificateCollection { clientCert };
            }

            socketsHttpHandler.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, _) =>
            {
                if (certService == null || cert == null)
                    return false;

                if (cert is X509Certificate2 x509)
                    return certService.ValidateServerCertificate(x509);

                using var loaded = X509CertificateLoader.LoadCertificate(cert.GetRawCertData());
                return certService.ValidateServerCertificate(loaded);
            };
        }
        else if (authMode == EInterServiceAuthMode.Jwt)
        {
            socketsHttpHandler.SslOptions.RemoteCertificateValidationCallback = delegate { return true; };
        }

        var methodConfig = new MethodConfig
        {
            Names = { MethodName.Default },
            RetryPolicy = new RetryPolicy
            {
                MaxAttempts = 5,
                InitialBackoff = TimeSpan.FromSeconds(1),
                MaxBackoff = TimeSpan.FromSeconds(5),
                BackoffMultiplier = 1.5,
                RetryableStatusCodes = { StatusCode.Unavailable }
            }
        };

        grpcClientFactoryOptions.Address = new Uri(effectiveAddress);
        grpcClientFactoryOptions.ChannelOptionsActions.Add(option =>
        {
            option.HttpHandler = socketsHttpHandler;
            option.MaxReceiveMessageSize = maxMessageSizeBytes;
            option.MaxSendMessageSize = maxMessageSizeBytes;
            if (authMode != EInterServiceAuthMode.Mtls)
            {
                option.Credentials = ChannelCredentials.Insecure;
                option.UnsafeUseInsecureChannelCallCredentials = true;
            }
            option.ServiceProvider = serviceProvider;
            option.ServiceConfig = new ServiceConfig
            {
                LoadBalancingConfigs = { new RoundRobinConfig() },
                MethodConfigs = { methodConfig }
            };
        });
    }

    private static string ResolveEffectiveAddress(string address, EInterServiceAuthMode authMode)
    {
        if (authMode == EInterServiceAuthMode.Mtls &&
            address.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return "https://" + address["http://".Length..];
        }

        if (authMode == EInterServiceAuthMode.ServiceMesh &&
            address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "http://" + address["https://".Length..];
        }

        return address;
    }
}
