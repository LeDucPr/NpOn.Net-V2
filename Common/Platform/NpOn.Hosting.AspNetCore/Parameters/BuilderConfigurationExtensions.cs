using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Configuration;

namespace Common.Applications.NpOn.CommonApplication.Parameters;

public static class BuilderConfigurationExtensions
{
    public static object? TryGetConfig(this IConfiguration configuration, EApplicationConfiguration key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.ResolveConfigValue(key);
    }
}
