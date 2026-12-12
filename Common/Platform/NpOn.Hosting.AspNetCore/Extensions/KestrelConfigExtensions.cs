using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

/// <summary>
/// Options for configuring Kestrel endpoint protocols and message limits.
/// </summary>
public sealed class NpOnKestrelOptions
{
    public HttpProtocols? Protocols { get; set; }
    public long MaxRequestBodySize { get; set; } = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes();
    public int KeepAliveTimeoutSeconds { get; set; } = InterServiceAuthConfigHelper.GetGrpcTimeoutSeconds();
}

public static class KestrelConfigExtensions
{
    /// <summary>
    /// Configures Kestrel default protocols, request body limits, and keep-alive timeouts without <c>out</c> parameters.
    /// </summary>
    public static IServiceCollection AddNpOnKestrel(
        this IServiceCollection services,
        Action<NpOnKestrelOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        HttpProtocols? configuredProtocols = EApplicationConfiguration.KestrelServerOptions.GetAppSettingConfig()
            .AsEmptyString().ToEnum<HttpProtocols>();

        var options = new NpOnKestrelOptions
        {
            Protocols = configuredProtocols,
            MaxRequestBodySize = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes(),
            KeepAliveTimeoutSeconds = InterServiceAuthConfigHelper.GetGrpcTimeoutSeconds()
        };
        configure?.Invoke(options);

        if (!options.Protocols.HasValue)
            return services;

        HttpProtocols resolvedProtocols = options.Protocols.Value;
        long maxBodySize = options.MaxRequestBodySize > 0
            ? options.MaxRequestBodySize
            : InterServiceAuthConfigHelper.DefaultGrpcMaxMessageSizeBytes;
        int keepAliveSeconds = options.KeepAliveTimeoutSeconds > 0
            ? options.KeepAliveTimeoutSeconds
            : InterServiceAuthConfigHelper.DefaultGrpcTimeoutSeconds;

        services.Configure<KestrelServerOptions>(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = maxBodySize;
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(keepAliveSeconds);
            kestrel.ConfigureEndpointDefaults(listenOptions =>
            {
                listenOptions.Protocols = resolvedProtocols;
            });
        });

        return services;
    }

    /// <summary>
    /// Compatibility wrapper preserving <c>out HttpProtocols? protocols</c> for legacy host programs.
    /// </summary>
    [Obsolete("Use AddNpOnKestrel() instead.")]
    public static IServiceCollection AddDefaultKestrelListenConfig(
        this IServiceCollection services,
        out HttpProtocols? protocols)
    {
        ArgumentNullException.ThrowIfNull(services);
        HttpProtocols? resolved = EApplicationConfiguration.KestrelServerOptions.GetAppSettingConfig()
            .AsEmptyString().ToEnum<HttpProtocols>();
        protocols = resolved;

        if (resolved.HasValue)
        {
            services.AddNpOnKestrel(opt => opt.Protocols = resolved);
        }

        return services;
    }

    public static HttpsConnectionAdapterOptions ConfigureInterServiceHttpsOptions(
        this HttpsConnectionAdapterOptions httpsOptions,
        IInterServiceCertificateService certificateService,
        ClientCertificateMode clientCertificateMode)
    {
        ArgumentNullException.ThrowIfNull(httpsOptions);
        ArgumentNullException.ThrowIfNull(certificateService);

        var serverCert = certificateService.GetServerCertificate()
                         ?? throw new InvalidOperationException(
                             "Inter-service mTLS is enabled, but the server certificate could not be loaded.");

        httpsOptions.ServerCertificate = serverCert;
        httpsOptions.ServerCertificateSelector = (_, _) => certificateService.GetServerCertificate() ?? serverCert;
        httpsOptions.ClientCertificateMode = clientCertificateMode;
        httpsOptions.AllowAnyClientCertificate();
        httpsOptions.ClientCertificateValidation = (cert, _, _) =>
            certificateService.ValidateClientCertificate(cert);
        return httpsOptions;
    }

    public static ListenOptions ApplyInterServiceMtls(
        this ListenOptions listenOptions,
        IInterServiceCertificateService certificateService,
        ClientCertificateMode clientCertificateMode)
    {
        ArgumentNullException.ThrowIfNull(listenOptions);
        ArgumentNullException.ThrowIfNull(certificateService);

        return listenOptions.UseHttps(httpsOptions =>
            httpsOptions.ConfigureInterServiceHttpsOptions(certificateService, clientCertificateMode));
    }

    public static IServiceCollection ApplyInterServiceMtls(
        this IServiceCollection services,
        ClientCertificateMode clientCertificateMode,
        string? serviceName = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<KestrelServerOptions>()
            .Configure<IInterServiceCertificateService, IServiceProvider>((options, certService, sp) =>
            {
                var rotationService = sp.GetService<ICertificateRotationService>();
                if (rotationService != null && !string.IsNullOrWhiteSpace(serviceName))
                {
                    rotationService.EnsureCertificatesExist(serviceName);
                    certService.ReloadCertificates();
                }

                options.ConfigureHttpsDefaults(httpsOptions =>
                    httpsOptions.ConfigureInterServiceHttpsOptions(certService, clientCertificateMode));
            });

        return services;
    }
}
