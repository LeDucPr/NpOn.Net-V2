using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.MinIoFactory;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.MinIoAppExtUse;

/// <summary>
/// Dependency injection compatibility extensions for registering MinIO UDAL services on <see cref="IServiceCollection"/>.
/// </summary>
public static class MinIoServiceCollectionExtensions
{
    internal const int DefaultConnectionNumber = 16;

    /// <summary>
    /// Registers MinIO UDAL services and <see cref="MinIoProviderRegistration"/>.
    /// </summary>
    public static IServiceCollection AddMinIo(
        this IServiceCollection services,
        string? connectionString = null,
        int? connectionNumber = null,
        IObjectPoolStore? poolStore = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnData().AddMinIo(connectionString, connectionNumber, poolStore);
        return services;
    }

    /// <summary>
    /// Registers MinIO UDAL services using <see cref="MinIoProviderOptions"/>.
    /// </summary>
    public static IServiceCollection AddMinIo(
        this IServiceCollection services,
        Action<MinIoProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnData().AddMinIo(configure);
        return services;
    }

    internal static void RegisterCore(IServiceCollection services, MinIoProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<INpOnDbProviderRegistration, MinIoProviderRegistration>());

        if (!options.Enabled)
        {
            return;
        }

        services.TryAddSingleton<IMinIoFactoryWrapper>(sp =>
        {
            IConfiguration? config = sp.GetService<IConfiguration>();

            int? resolvedNum = options.ConnectionNumber is > 0 ? options.ConnectionNumber : null;
            if (!resolvedNum.HasValue && config != null &&
                int.TryParse(
                    config.ResolveConfigValue(EApplicationConfiguration.MinIoConnectionNumber) ?? config["ConnectionNumber"],
                    out int cfgNum) &&
                cfgNum > 0)
            {
                resolvedNum = cfgNum;
            }

            int finalConnectionNumber = resolvedNum ?? DefaultConnectionNumber;
            _ = options.PoolStore ?? sp.GetService<IObjectPoolStore>();

            if (!string.IsNullOrWhiteSpace(options.Endpoint) ||
                !string.IsNullOrWhiteSpace(options.AccessKey) ||
                !string.IsNullOrWhiteSpace(options.SecretKey))
            {
                var connectOptions = new MinIoConnectOptions()
                    .SetEndpoint(options.Endpoint ?? config?.ResolveConfigValue(EApplicationConfiguration.MinIoEndpoint) ?? string.Empty)
                    .SetCredentials(
                        options.AccessKey ?? config?.ResolveConfigValue(EApplicationConfiguration.MinIoAccessKey) ?? string.Empty,
                        options.SecretKey ?? config?.ResolveConfigValue(EApplicationConfiguration.MinIoSecretKey) ?? string.Empty)
                    .SetRegion(options.Region)
                    .SetUseSsl(options.UseSsl);

                if (!string.IsNullOrWhiteSpace(options.DefaultBucket))
                {
                    connectOptions.SetDefaultBucket(options.DefaultBucket);
                }

                if (options.ObjectLock != null)
                {
                    connectOptions.SetObjectLock(options.ObjectLock);
                }

                return new MinIoFactoryWrapper(connectOptions, finalConnectionNumber, options.IsUseCaching);
            }

            string? resolvedConnection = !string.IsNullOrWhiteSpace(options.ConnectionString)
                ? options.ConnectionString
                : config?.ResolveConfigValue(EApplicationConfiguration.MinIoConnectionString)
                  ?? config?["ConnectionString"]
                  ?? EApplicationConfiguration.MinIoConnectionString.GetAppSettingConfig();

            if (!string.IsNullOrWhiteSpace(resolvedConnection))
            {
                return new MinIoFactoryWrapper(resolvedConnection, finalConnectionNumber, options.IsUseCaching);
            }

            var fallbackOptions = new MinIoConnectOptions()
                .SetEndpoint(config?.ResolveConfigValue(EApplicationConfiguration.MinIoEndpoint) ?? string.Empty)
                .SetCredentials(
                    config?.ResolveConfigValue(EApplicationConfiguration.MinIoAccessKey) ?? string.Empty,
                    config?.ResolveConfigValue(EApplicationConfiguration.MinIoSecretKey) ?? string.Empty)
                .SetRegion(options.Region)
                .SetUseSsl(options.UseSsl);

            if (!string.IsNullOrWhiteSpace(options.DefaultBucket))
            {
                fallbackOptions.SetDefaultBucket(options.DefaultBucket);
            }

            return new MinIoFactoryWrapper(fallbackOptions, finalConnectionNumber, options.IsUseCaching);
        });
    }
}
