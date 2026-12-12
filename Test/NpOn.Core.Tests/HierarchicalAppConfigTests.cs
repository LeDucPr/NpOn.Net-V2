using Common.Applications.NpOn.CommonApplication.Parameters;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Configuration;

namespace NpOn.Core.Tests;

/// <summary>
/// Verifies hierarchical configuration grouping (<c>Section:SubSection:Key</c>),
/// backward-compatible legacy flat-key fallback, provider precedence, and live
/// <c>appsettings.yaml</c> loading across all 4 service hosts.
/// </summary>
public class HierarchicalAppConfigTests
{
    [Fact]
    public void AllAppConfigAndUrlEnumMembers_ShouldUseHierarchicalCanonicalKeys()
    {
        foreach (EApplicationConfiguration member in Enum.GetValues<EApplicationConfiguration>())
        {
            string canonical = member.GetCanonicalConfigKey();
            Assert.False(string.IsNullOrWhiteSpace(canonical), $"{member} must have a canonical config key.");
            Assert.Contains(":", canonical, StringComparison.Ordinal);
        }

        foreach (EUrlConfiguration member in Enum.GetValues<EUrlConfiguration>())
        {
            string canonical = member.GetCanonicalConfigKey();
            Assert.StartsWith("ServiceUrls:", canonical, StringComparison.Ordinal);
        }

        Assert.Equal("InterService:Certificate:ValidityDays",
            EApplicationConfiguration.InterServiceCertificateValidityDays.GetCanonicalConfigKey());
        Assert.Equal("Kestrel:EndpointDefaults:Protocols",
            EApplicationConfiguration.KestrelServerOptions.GetCanonicalConfigKey());
    }

    [Fact]
    public void ResolveConfigValue_ShouldRespectProviderPrecedenceAcrossHierarchicalAndLegacyKeys()
    {
        // Lower-precedence provider (e.g. appsettings.yaml) uses new hierarchical keys.
        var yamlLayer = new Dictionary<string, string?>
        {
            ["InterService:AuthMode"] = "Jwt",
            ["InterService:Certificate:ValidityDays"] = "90",
            ["Databases:Postgres:ConnectionNumber"] = "100",
            ["ServiceUrls:Account"] = "http://localhost:40004"
        };

        // Higher-precedence provider (e.g. Kubernetes/Docker env vars) mixes legacy flat and canonical keys.
        var envLayer = new Dictionary<string, string?>
        {
            ["InterServiceAuthMode"] = "ServiceMesh",
            ["InterService:Certificate:ValidityDays"] = "180",
            ["InterServiceCertificateValidityDays"] = "45", // canonical in same provider must win over legacy
            ["AccountServiceUrl"] = "http://account-service.npon-apps.svc.cluster.local:40004"
        };

        IConfigurationRoot config = new ConfigurationBuilder()
            .AddInMemoryCollection(yamlLayer)
            .AddInMemoryCollection(envLayer)
            .Build();

        // Legacy flat env var overrides hierarchical YAML default.
        Assert.Equal("ServiceMesh", config.ResolveConfigValue(EApplicationConfiguration.InterServiceAuthMode));
        Assert.Equal("http://account-service.npon-apps.svc.cluster.local:40004",
            config.ResolveConfigValue(EUrlConfiguration.AccountServiceUrl));

        // Canonical key wins over legacy key within the same provider.
        Assert.Equal("180", config.ResolveConfigValue(EApplicationConfiguration.InterServiceCertificateValidityDays));

        // Un-overridden YAML hierarchical value remains intact.
        Assert.Equal("100", config.ResolveConfigValue(EApplicationConfiguration.PostgresConnectionNumber));
    }

    [Fact]
    public void TryGetConfig_ShouldResolveHierarchicalHostKeys()
    {
        IConfigurationRoot config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Host:Domain"] = "http://0.0.0.0",
                ["Host:Port"] = "14023",
                ["Grpc:DnsRefreshIntervalSeconds"] = "60"
            })
            .Build();

        Assert.Equal("http://0.0.0.0", config.TryGetConfig(EApplicationConfiguration.HostDomain));
        Assert.Equal("14023", config.TryGetConfig(EApplicationConfiguration.HostPort));
        Assert.Equal("60", config.TryGetConfig(EApplicationConfiguration.DnsRefreshInterval));
    }

    [Theory]
    [InlineData("Controllers/NpOn.SSO/appsettings.yaml", "SSO", "14023", "90")]
    [InlineData("MicroServices/Account/Service/NpOn.AccountService/appsettings.yaml", "AccountService", "40004", "90")]
    [InlineData("MicroServices/Query/Service/NpOn.QueryService/appsettings.yaml", "QueryService", "40000", "90")]
    [InlineData("MicroServices/Tracker/Service/NpOn.TrackerService/appsettings.yaml", "TrackerService", "40003", "90")]
    public void ServiceAppsettingsYaml_ShouldLoadAllExpectedHierarchicalSections(
        string relativeYamlPath,
        string expectedAppName,
        string expectedPort,
        string expectedCertValidityDays)
    {
        string repoRoot = ResolveRepoRoot();
        string fullPath = Path.Combine(repoRoot, relativeYamlPath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(fullPath), $"Missing appsettings.yaml at {fullPath}");

        IConfigurationRoot config = new ConfigurationBuilder()
            .AddYamlFile(fullPath, optional: false, reloadOnChange: false)
            .Build();

        Assert.Equal(expectedAppName, config.ResolveConfigValue(EApplicationConfiguration.AppName));
        Assert.Equal(expectedPort, config.ResolveConfigValue(EApplicationConfiguration.HostPort));
        Assert.Equal("http://0.0.0.0", config.ResolveConfigValue(EApplicationConfiguration.HostDomain));
        Assert.Equal("Http2", config.ResolveConfigValue(EApplicationConfiguration.KestrelServerOptions));
        Assert.Equal("Jwt", config.ResolveConfigValue(EApplicationConfiguration.InterServiceAuthMode));
        Assert.Equal(expectedCertValidityDays,
            config.ResolveConfigValue(EApplicationConfiguration.InterServiceCertificateValidityDays));
        Assert.Equal("60", config.ResolveConfigValue(EApplicationConfiguration.DnsRefreshInterval));
        Assert.Equal("true", config.ResolveConfigValue(EApplicationConfiguration.IsUseGrpcStandardMode), ignoreCase: true);
        Assert.False(string.IsNullOrWhiteSpace(config.ResolveConfigValue(EApplicationConfiguration.JwtTokensKey)));
        Assert.False(string.IsNullOrWhiteSpace(config.ResolveConfigValue(EApplicationConfiguration.InterServiceSecretKey)));
    }

    [Fact]
    public void AccountAndTrackerAppsettingsYaml_ShouldResolveDatabaseMessagingAndServiceUrls()
    {
        string repoRoot = ResolveRepoRoot();

        IConfigurationRoot accountCfg = new ConfigurationBuilder()
            .AddYamlFile(Path.Combine(repoRoot, "MicroServices", "Account", "Service", "NpOn.AccountService", "appsettings.yaml"),
                optional: false, reloadOnChange: false)
            .Build();

        Assert.Equal("true", accountCfg.ResolveConfigValue(EApplicationConfiguration.IsUsePostgres), ignoreCase: true);
        Assert.Contains("Database=account", accountCfg.ResolveConfigValue(EApplicationConfiguration.PostgresConnectionString));
        Assert.Equal("100", accountCfg.ResolveConfigValue(EApplicationConfiguration.PostgresConnectionNumber));
        Assert.Equal("true", accountCfg.ResolveConfigValue(EApplicationConfiguration.IsUseRabbitMq), ignoreCase: true);
        Assert.Equal("NpOn_V2.AccountService", accountCfg.ResolveConfigValue(EApplicationConfiguration.RabbitMqExchangeName));
        Assert.Equal("http://localhost:40000", accountCfg.ResolveConfigValue(EUrlConfiguration.QueryServiceUrl));
        Assert.Equal("http://localhost:40003", accountCfg.ResolveConfigValue(EUrlConfiguration.TrackerServiceUrl));

        IConfigurationRoot trackerCfg = new ConfigurationBuilder()
            .AddYamlFile(Path.Combine(repoRoot, "MicroServices", "Tracker", "Service", "NpOn.TrackerService", "appsettings.yaml"),
                optional: false, reloadOnChange: false)
            .Build();

        Assert.Equal("true", trackerCfg.ResolveConfigValue(EApplicationConfiguration.IsUseClickhouse), ignoreCase: true);
        Assert.Contains("Database=np_on_db", trackerCfg.ResolveConfigValue(EApplicationConfiguration.ClickhouseConnectionString));
        Assert.Equal("100", trackerCfg.ResolveConfigValue(EApplicationConfiguration.ClickhouseConnectionNumber));
        Assert.Equal("200", trackerCfg.ResolveConfigValue(EApplicationConfiguration.RedisConnectionNumber));
    }

    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "NpOnV2.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate NpOnV2.sln from test output directory.");
    }
}
