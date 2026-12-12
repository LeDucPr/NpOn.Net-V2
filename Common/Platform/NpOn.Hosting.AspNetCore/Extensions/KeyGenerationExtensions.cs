using System.Security.Cryptography;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class KeyGenerationExtensions
{
    /// <summary>
    /// Registers ASP.NET Core DataProtection with AES-256 + HMAC-SHA512 and lazy filesystem key repository setup.
    /// Avoids filesystem writes or Console output during DI registration.
    /// </summary>
    public static IServiceCollection AddDefaultDataProtection(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        string appName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();
        bool disableAutoKeyGen = !EApplicationConfiguration.IsUseDataProtectionAutomaticKeyGeneration
            .GetAppSettingConfig().AsDefaultBool();

        IDataProtectionBuilder dataProtectionBuilder = services.AddDataProtection()
            .SetApplicationName(appName)
            .UseCustomCryptographicAlgorithms(new ManagedAuthenticatedEncryptorConfiguration
            {
                EncryptionAlgorithmType = typeof(Aes),
                EncryptionAlgorithmKeySize = 256,
                ValidationAlgorithmType = typeof(HMACSHA512)
            });

        if (disableAutoKeyGen)
            dataProtectionBuilder.DisableAutomaticKeyGeneration();

        services.AddOptions<KeyManagementOptions>()
            .Configure<ILoggerFactory>((kmOptions, loggerFactory) =>
            {
                var logger = loggerFactory.CreateLogger(nameof(KeyGenerationExtensions));
                string keyPath = ResolveKeyDirectory(appName, logger);
                kmOptions.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(keyPath), loggerFactory);
            });

        return services;
    }

    /// <summary>
    /// Compatibility alias delegating to <see cref="AddDefaultDataProtection"/>.
    /// </summary>
    [Obsolete("Use AddDefaultDataProtection() instead.")]
    public static IServiceCollection UseDefaultKeyGenerationMode(this IServiceCollection services) =>
        services.AddDefaultDataProtection();

    private static string ResolveKeyDirectory(string appName, ILogger logger)
    {
        string primaryPath = OperatingSystem.IsLinux() && Directory.Exists("/home/app")
            ? Path.Combine("/home/app", ".aspnet", appName, "DataProtection-Keys")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), appName, "DataProtection-Keys");

        try
        {
            if (!Directory.Exists(primaryPath))
                Directory.CreateDirectory(primaryPath);
            return primaryPath;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            string fallbackPath = Path.Combine(Path.GetTempPath(), appName, "Keys");
            logger.LogWarning(ex,
                "Could not create DataProtection key path '{PrimaryPath}'. Falling back to '{FallbackPath}'.",
                primaryPath,
                fallbackPath);
            if (!Directory.Exists(fallbackPath))
                Directory.CreateDirectory(fallbackPath);
            return fallbackPath;
        }
    }
}
