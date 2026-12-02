using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core.Interceptors;
using Grpc.Net.Client.Balancer;
using ProtoBuf.Grpc.Server;

namespace Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;

public static class AddGrpcServiceCollectionExtensions
{
    public static IServiceCollection AddGrpcDefaultMode(this IServiceCollection services)
    {
        int maxMessageSizeBytes = InterServiceAuthConfigHelper.GetGrpcMaxMessageSizeBytes();

        // common grpc
        services.AddCodeFirstGrpcReflection();
        services.AddCodeFirstGrpc(config =>
        {
            config.ResponseCompressionLevel = System.IO.Compression.CompressionLevel.NoCompression;
            config.MaxReceiveMessageSize = maxMessageSizeBytes;
            config.MaxSendMessageSize = maxMessageSizeBytes;
            //config.Interceptors.Add<>();
        });

        // internal service ??
        if (EApplicationConfiguration.IsUseEnableUnencryptedMode.GetAppSettingConfig().AsDefaultBool())
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        int dnsRefreshSeconds = EApplicationConfiguration.DnsRefreshInterval.GetAppSettingConfig().AsDefaultInt();
        services.AddSingleton<ResolverFactory>(
            new DnsResolverFactory(refreshInterval: TimeSpan.FromSeconds(dnsRefreshSeconds)));
        services.AddGrpc(options =>
        {
            options.MaxReceiveMessageSize = maxMessageSizeBytes;
            options.MaxSendMessageSize = maxMessageSizeBytes;
        });
        return services;
    }

    public static IServiceCollection AddGrpcServerInterceptor<TInterceptor>(this IServiceCollection services)
        where TInterceptor : Interceptor
    {
        services.AddSingleton<TInterceptor>();
        return services;
    }
}