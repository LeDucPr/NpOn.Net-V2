using System.Net;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.HttpOverrides;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class ForwardHeaderExtensions
{
    public static IServiceCollection UseDefaultForwardHeaderOptionMode(this IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            bool isUseMultiDomainInHost =
                EApplicationConfiguration.IsUseMultiDomainInHost.GetAppSettingConfig().AsDefaultBool();
            if (isUseMultiDomainInHost)
                options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;

            options.ForwardLimit = InterServiceAuthConfigHelper.DefaultForwardedHeadersLimit;

            // Ensure loopback proxies remain trusted by default while never trusting arbitrary external IPs
            if (!options.KnownProxies.Contains(IPAddress.Loopback))
                options.KnownProxies.Add(IPAddress.Loopback);
            if (!options.KnownProxies.Contains(IPAddress.IPv6Loopback))
                options.KnownProxies.Add(IPAddress.IPv6Loopback);

            foreach (var entry in InterServiceAuthConfigHelper.GetTrustedForwardedProxies())
            {
                if (entry.Contains('/', StringComparison.Ordinal))
                {
                    if (System.Net.IPNetwork.TryParse(entry, out var network) && !options.KnownIPNetworks.Contains(network))
                        options.KnownIPNetworks.Add(network);
                }
                else if (IPAddress.TryParse(entry, out var ip) && !options.KnownProxies.Contains(ip))
                {
                    options.KnownProxies.Add(ip);
                }
            }
        });
        return services;
    }
}