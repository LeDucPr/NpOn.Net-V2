using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.YugaByteAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering YugaByteDB (YSQL) UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class YugaByteServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 100;

    /// <summary>
    /// Registers YugaByteDB UDAL services and <see cref="YugaByteProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddYugaBytePg(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddYugaByte(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers YugaByteDB UDAL services and <see cref="YugaByteProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddYugaByte(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddYugaByte(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers YugaByteDB UDAL services using <see cref="YugaByteProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddYugaByte(
        this IServiceCollection services,
        Action<YugaByteProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddYugaByte(configure);
        return services;
    }

    internal static void RegisterCore(
        IServiceCollection services,
        YugaByteProviderOptions options,
        bool enforceAppToggleWhenNoConnectionString = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, YugaByteProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        if (enforceAppToggleWhenNoConnectionString && string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            string? configuredToggle = EApplicationConfiguration.IsUseYugaBytePg.GetAppSettingConfig();
            if (!string.IsNullOrWhiteSpace(configuredToggle) && !configuredToggle.AsDefaultBool())
            {
                return;
            }
        }

        services.TryAddSingleton<IYugaByteFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();
            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.YugaBytePgConnectStrings)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.YugaBytePgConnectStrings.GetAppSettingConfig();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.YugaBytePgConnectionNumber)
                    ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            if (!resolvedNum.HasValue)
            {
                int staticNum = EApplicationConfiguration.YugaBytePgConnectionNumber.GetAppSettingConfig().AsDefaultInt();
                if (staticNum > 0)
                {
                    resolvedNum = staticNum;
                }
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            IObjectPoolStore? resolvedPoolStore = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            return new YugaByteFactoryWrapper(
                resolvedConnection ?? string.Empty,
                resolvedPoolStore,
                finalConnectionNumber,
                options.IsUseCaching);
        });
    }
}
