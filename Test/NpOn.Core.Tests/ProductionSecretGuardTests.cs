using System.Runtime.Versioning;
using System.Text;
using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.NpOn.CommonApplication;
using Common.Applications.NpOn.CommonHttpApplication;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NpOn.Core.Tests.Infrastructure;

namespace NpOn.Core.Tests;

[Collection("SecurityHardeningEnv")]
public class ProductionSecretGuardTests
{
    private const string StrongJwtSigningKey =
        "Prod-Edge-Jwt-Signing-Key-2026-Strong-Random-Material-64-Chars-OK!";

    private const string StrongInterServiceSecret =
        "Prod-InterService-HMAC-Secret-2026-Strong-Random-Material-64-Chars!";

    private const string StrongCertPassword =
        "Prod_Cert_Pfx_Passphrase_2026!#Strong";

    private const string StrongPasswordWithSubstring =
        "password_Prod$2026_StrongKey!";

    [Fact]
    public void ResolveIsDevEnvironment_RespectsAppConfigOverrideOverHostEnvironment()
    {
        var devEnv = new StubHostEnvironment(Environments.Development);
        var prodEnv = new StubHostEnvironment(Environments.Production);

        IConfigurationRoot explicitFalse = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false"
        });
        Assert.False(ProductionSecretGuard.ResolveIsDevEnvironment(explicitFalse, devEnv));
        Assert.False(ProductionSecretGuard.ResolveIsDevEnvironment(explicitFalse, prodEnv));

        IConfigurationRoot explicitTrue = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "true"
        });
        Assert.True(ProductionSecretGuard.ResolveIsDevEnvironment(explicitTrue, prodEnv));
        Assert.True(ProductionSecretGuard.ResolveIsDevEnvironment(explicitTrue, null));

        IConfigurationRoot omitted = BuildConfig(new Dictionary<string, string?>());
        Assert.True(ProductionSecretGuard.ResolveIsDevEnvironment(omitted, devEnv));
        Assert.False(ProductionSecretGuard.ResolveIsDevEnvironment(omitted, prodEnv));
        Assert.False(ProductionSecretGuard.ResolveIsDevEnvironment(omitted, null));

        // Even with ASPNETCORE_ENVIRONMENT=Development, App:IsDevEnvironment=false must fail fast.
        string? originalAspNetEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", Environments.Development);
            IConfigurationRoot devEnvWithProdGuard = BuildConfig(new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:Jwt:SecretKey"] = ProductionSecretGuard.SampleInterServiceSecretKey
            });

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ProductionSecretGuard.ValidateOrThrow(devEnvWithProdGuard, devEnv));
            Assert.Contains("InterService:Jwt:SecretKey", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(ProductionSecretGuard.SampleInterServiceSecretKey, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", originalAspNetEnv);
        }
    }

    public static IEnumerable<object[]> CoreAuthSecretFailureCases()
    {
        // Default JwtTokensKey rejected even when requireJwtSigningKey is true OR false (leak detection).
        yield return
        [
            "Default JwtSigningKey with requireJwtSigningKey=true",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
                ["Auth:Jwt:SigningKey"] = ProductionSecretGuard.SampleDevJwtSigningKey
            },
            true,
            new[] { "Auth:Jwt:SigningKey" },
            new[] { ProductionSecretGuard.SampleDevJwtSigningKey }
        ];

        yield return
        [
            "Default JwtSigningKey leak with requireJwtSigningKey=false",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
                ["Auth:Jwt:SigningKey"] = ProductionSecretGuard.SampleDevJwtSigningKey
            },
            false,
            new[] { "Auth:Jwt:SigningKey" },
            new[] { ProductionSecretGuard.SampleDevJwtSigningKey }
        ];

        yield return
        [
            "Missing JwtSigningKey when requireJwtSigningKey=true",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret
            },
            true,
            new[] { "Auth:Jwt:SigningKey" },
            Array.Empty<string>()
        ];

        const string shortJwtKey = "ShortJwtKey_31_Chars_1234567890";
        yield return
        [
            "Short (< 32 chars) JwtSigningKey when requireJwtSigningKey=true",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
                ["Auth:Jwt:SigningKey"] = shortJwtKey
            },
            true,
            new[] { "Auth:Jwt:SigningKey" },
            new[] { shortJwtKey }
        ];

        yield return
        [
            "Default InterService:Jwt:SecretKey",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:AuthMode"] = "Jwt",
                ["InterService:Jwt:SecretKey"] = ProductionSecretGuard.SampleInterServiceSecretKey
            },
            false,
            new[] { "InterService:Jwt:SecretKey" },
            new[] { ProductionSecretGuard.SampleInterServiceSecretKey }
        ];

        yield return
        [
            "Missing InterService:Jwt:SecretKey",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:AuthMode"] = "Jwt"
            },
            false,
            new[] { "InterService:Jwt:SecretKey" },
            Array.Empty<string>()
        ];

        const string shortInterServiceKey = "TooShortInterSvc_Key_31Chars_12";
        yield return
        [
            "Short (< 32 chars) InterService:Jwt:SecretKey in Jwt mode",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:AuthMode"] = "Jwt",
                ["InterService:Jwt:SecretKey"] = shortInterServiceKey
            },
            false,
            new[] { "InterService:Jwt:SecretKey" },
            new[] { shortInterServiceKey }
        ];

        yield return
        [
            "Default mTLS Client and Server Certificate Passwords",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:AuthMode"] = "Mtls",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
                ["InterService:Certificate:Client:Password"] = ProductionSecretGuard.SampleCertPassword,
                ["InterService:Certificate:Server:Password"] = ProductionSecretGuard.SampleCertPassword
            },
            false,
            new[]
            {
                "InterService:Certificate:Client:Password",
                "InterService:Certificate:Server:Password"
            },
            new[] { ProductionSecretGuard.SampleCertPassword }
        ];

        yield return
        [
            "Missing mTLS Certificate Passwords when AuthMode=Mtls",
            new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false",
                ["InterService:AuthMode"] = "Mtls",
                ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret
            },
            false,
            new[]
            {
                "InterService:Certificate:Client:Password",
                "InterService:Certificate:Server:Password"
            },
            Array.Empty<string>()
        ];
    }

    [Theory]
    [MemberData(nameof(CoreAuthSecretFailureCases))]
    public void ValidateOrThrow_WhenProduction_RejectsWeakOrDefaultAuthAndCertSecrets(
        string scenario,
        Dictionary<string, string?> settings,
        bool requireJwtSigningKey,
        string[] expectedKeyNames,
        string[] forbiddenSecretValues)
    {
        _ = scenario;
        IConfigurationRoot config = BuildConfig(settings);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecretGuard.ValidateOrThrow(config, requireJwtSigningKey: requireJwtSigningKey));

        foreach (string key in expectedKeyNames)
        {
            Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        }

        foreach (string secret in forbiddenSecretValues)
        {
            Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
        }
    }

    public static IEnumerable<object[]> DatabaseAndMessagingFailureCases()
    {
        const string strongPg = "Host=pg.prod;Port=5432;Username=npon_app;Password=Strong_Prod_Pg#2026!;Database=account;";
        const string strongCh = "Host=ch.prod;Port=8123;User=npon_ch;Password=Strong_Prod_Ch#2026!;Database=np_on_db;";
        const string strongMssql = "Server=mssql.prod;Database=np_on_db;User Id=npon_ms;Password=Strong_Prod_Ms#2026!;";
        const string strongMySql = "Server=mysql.prod;Port=3306;Database=np_on_db;Uid=npon_my;Pwd=Strong_Prod_My#2026!;";

        yield return
        [
            "Databases:Postgres:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Postgres:Enabled"] = "true",
                ["Databases:Postgres:ConnectionString"] = "Host=localhost;Port=5432;Username=postgres;Password=password;Database=account;"
            },
            new[] { "Password=password", "Host=localhost;Port=5432" }
        ];

        yield return
        [
            "Databases:Postgres:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Postgres:Enabled"] = "true",
                ["Databases:Postgres:ConnectionString"] = "Host=pg.prod;Application Name=John's App;Username=postgres;Password=password;Database=account;"
            },
            new[] { "Password=password", "John's App", "Host=pg.prod" }
        ];

        yield return
        [
            "Databases:Postgres:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Postgres:Enabled"] = "true",
                ["Databases:Postgres:ConnectionString"] = "Host=pg.prod;Username=postgres;Password=StrongProd$2026!;Password=password"
            },
            new[] { "StrongProd$2026!", "Password=password", "Host=pg.prod" }
        ];

        yield return
        [
            "Databases:Postgres:ReadReplicaConnectionStrings",
            new Dictionary<string, string?>
            {
                ["Databases:Postgres:Enabled"] = "true",
                ["Databases:Postgres:ConnectionString"] = strongPg,
                ["Databases:Postgres:ReadReplicaConnectionStrings"] = "Host=pg-ro.prod;Port=5432;Username=postgres;Password=password;Database=account;"
            },
            new[] { "Password=password", "Host=pg-ro.prod" }
        ];

        yield return
        [
            "Databases:ClickHouse:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:ClickHouse:Enabled"] = "true",
                ["Databases:ClickHouse:ConnectionString"] = "Host=192.168.1.11;Port=8123;User=default;Password=password;Database=np_on_db;"
            },
            new[] { "Password=password", "Host=192.168.1.11" }
        ];

        yield return
        [
            "Databases:ClickHouse:ReadReplicaConnectionStrings",
            new Dictionary<string, string?>
            {
                ["Databases:ClickHouse:Enabled"] = "true",
                ["Databases:ClickHouse:ConnectionString"] = strongCh,
                ["Databases:ClickHouse:ReadReplicaConnectionStrings"] = "Host=ch-ro.prod;Port=8123;User=default;Password=password;Database=np_on_db;"
            },
            new[] { "Password=password", "Host=ch-ro.prod" }
        ];

        yield return
        [
            "Databases:Mssql:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Mssql:Enabled"] = "true",
                ["Databases:Mssql:ConnectionString"] = "Server=localhost;Database=np_on_db;User Id=sa;Password=password;"
            },
            new[] { "Password=password", "Server=localhost" }
        ];

        yield return
        [
            "Databases:Mssql:ReadReplicaConnectionStrings",
            new Dictionary<string, string?>
            {
                ["Databases:Mssql:Enabled"] = "true",
                ["Databases:Mssql:ConnectionString"] = strongMssql,
                ["Databases:Mssql:ReadReplicaConnectionStrings"] = "Server=mssql-ro.prod;Database=np_on_db;Uid=sa;Pwd=123456;"
            },
            new[] { "Pwd=123456", "Server=mssql-ro.prod" }
        ];

        yield return
        [
            "Databases:MySql:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:MySql:Enabled"] = "true",
                ["Databases:MySql:ConnectionString"] = "Server=127.0.0.1;Port=3306;Database=np_on_db;Uid=root;Pwd=root;"
            },
            new[] { "Pwd=root", "Server=127.0.0.1" }
        ];

        yield return
        [
            "Databases:MySql:ReadReplicaConnectionStrings",
            new Dictionary<string, string?>
            {
                ["Databases:MySql:Enabled"] = "true",
                ["Databases:MySql:ConnectionString"] = strongMySql,
                ["Databases:MySql:ReadReplicaConnectionStrings"] = "Server=mysql-ro.prod;Port=3306;Database=np_on_db;Uid=root;Pwd=password;"
            },
            new[] { "Pwd=password", "Server=mysql-ro.prod" }
        ];

        yield return
        [
            "Databases:YugaBytePg:ConnectionStrings",
            new Dictionary<string, string?>
            {
                ["Databases:YugaBytePg:Enabled"] = "true",
                ["Databases:YugaBytePg:ConnectionStrings"] = "Host=127.0.0.1;Port=5433;Username=yugabyte;Password=yugabyte;Database=yugabyte;"
            },
            new[] { "Password=yugabyte", "Port=5433" }
        ];

        yield return
        [
            "Databases:MongoDb:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:MongoDb:Enabled"] = "true",
                ["Databases:MongoDb:ConnectionString"] = "mongodb://admin:password@127.0.0.1:27017/?authSource=admin"
            },
            new[] { "mongodb://admin:password@", "127.0.0.1:27017" }
        ];

        yield return
        [
            "Databases:Redis:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Redis:Enabled"] = "true",
                ["Databases:Redis:ConnectionString"] = "localhost:6379,user=default,password=NpOn.Net-V2_Dragonfly"
            },
            new[] { "NpOn.Net-V2_Dragonfly", "localhost:6379" }
        ];

        yield return
        [
            "Databases:Redis:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:Redis:Enabled"] = "true",
                ["Databases:Redis:ConnectionString"] = "localhost:6379,user=default,password=password"
            },
            new[] { "password=password", "localhost:6379" }
        ];

        yield return
        [
            "Databases:MinIo:AccessKey",
            new Dictionary<string, string?>
            {
                ["Databases:MinIo:Enabled"] = "true",
                ["Databases:MinIo:AccessKey"] = "minioadmin",
                ["Databases:MinIo:SecretKey"] = "Strong_MinIo_Secret_Key_2026!"
            },
            new[] { "minioadmin" }
        ];

        yield return
        [
            "Databases:MinIo:SecretKey",
            new Dictionary<string, string?>
            {
                ["Databases:MinIo:Enabled"] = "true",
                ["Databases:MinIo:AccessKey"] = "prod_minio_user",
                ["Databases:MinIo:SecretKey"] = "minioadmin"
            },
            new[] { "minioadmin" }
        ];

        yield return
        [
            "Databases:MinIo:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Databases:MinIo:Enabled"] = "true",
                ["Databases:MinIo:ConnectionString"] = "http://minioadmin:minioadmin@localhost:9000"
            },
            new[] { "minioadmin", "http://minioadmin:minioadmin@localhost:9000" }
        ];

        yield return
        [
            "Messaging:RabbitMq:ConnectionString",
            new Dictionary<string, string?>
            {
                ["Messaging:RabbitMq:Enabled"] = "true",
                ["Messaging:RabbitMq:ConnectionString"] = "amqp://rabbitmq:password@localhost:5672/"
            },
            new[] { "amqp://rabbitmq:password@", "localhost:5672" }
        ];

        yield return
        [
            "Messaging:Kafka:Sasl:Password",
            new Dictionary<string, string?>
            {
                ["Messaging:Kafka:Enabled"] = "true",
                ["Messaging:Kafka:Sasl:Username"] = "npon_admin",
                ["Messaging:Kafka:Sasl:Password"] = ProductionSecretGuard.SampleKafkaSaslPassword
            },
            new[] { ProductionSecretGuard.SampleKafkaSaslPassword }
        ];
    }

    [Theory]
    [MemberData(nameof(DatabaseAndMessagingFailureCases))]
    public void ValidateOrThrow_WhenProduction_RejectsSampleDatabaseAndMessagingSecrets(
        string expectedOffendingKey,
        Dictionary<string, string?> engineSettings,
        string[] forbiddenSubstrings)
    {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["Auth:Jwt:SigningKey"] = StrongJwtSigningKey
        };

        foreach (var kv in engineSettings)
        {
            merged[kv.Key] = kv.Value;
        }

        IConfigurationRoot config = BuildConfig(merged);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecretGuard.ValidateOrThrow(config, requireJwtSigningKey: true));

        Assert.Contains(expectedOffendingKey, ex.Message, StringComparison.Ordinal);
        foreach (string forbidden in forbiddenSubstrings)
        {
            Assert.DoesNotContain(forbidden, ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ValidateOrThrow_WhenProduction_IgnoresDisabledDatabasesAndMessaging()
    {
        IConfigurationRoot config = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["Auth:Jwt:SigningKey"] = StrongJwtSigningKey,
            ["Databases:Postgres:Enabled"] = "false",
            ["Databases:Postgres:ConnectionString"] = "Host=localhost;Port=5432;Username=postgres;Password=password;Database=account;",
            ["Databases:Redis:Enabled"] = "false",
            ["Databases:Redis:ConnectionString"] = "localhost:6379,user=default,password=NpOn.Net-V2_Dragonfly",
            ["Messaging:RabbitMq:Enabled"] = "false",
            ["Messaging:RabbitMq:ConnectionString"] = "amqp://rabbitmq:password@localhost:5672/",
            ["Messaging:Kafka:Enabled"] = "false",
            ["Messaging:Kafka:Sasl:Username"] = "npon_admin",
            ["Messaging:Kafka:Sasl:Password"] = ProductionSecretGuard.SampleKafkaSaslPassword
        });

        Assert.Empty(ProductionSecretGuard.Validate(config, requireJwtSigningKey: true));
        ProductionSecretGuard.ValidateOrThrow(config, requireJwtSigningKey: true);
    }

    [Theory]
    [InlineData(
        "Controllers/NpOn.SSO/appsettings.yaml",
        true,
        new[] { "Auth:Jwt:SigningKey", "InterService:Jwt:SecretKey" })]
    [InlineData(
        "MicroServices/Account/Service/NpOn.AccountService/appsettings.yaml",
        true,
        new[]
        {
            "Auth:Jwt:SigningKey",
            "InterService:Jwt:SecretKey",
            "Databases:Postgres:ConnectionString",
            "Databases:Redis:ConnectionString",
            "Messaging:RabbitMq:ConnectionString"
        })]
    [InlineData(
        "MicroServices/Query/Service/NpOn.QueryService/appsettings.yaml",
        false,
        new[]
        {
            "Auth:Jwt:SigningKey",
            "InterService:Jwt:SecretKey",
            "Databases:Postgres:ConnectionString",
            "Databases:Redis:ConnectionString"
        })]
    [InlineData(
        "MicroServices/Tracker/Service/NpOn.TrackerService/appsettings.yaml",
        false,
        new[]
        {
            "Auth:Jwt:SigningKey",
            "InterService:Jwt:SecretKey",
            "Databases:ClickHouse:ConnectionString",
            "Databases:Redis:ConnectionString"
        })]
    public void ValidateOrThrow_RealHostAppsettingsYaml_WithIsDevEnvironmentFalse_MustFailFastWithoutSecretLeak(
        string relativeYamlPath,
        bool requireJwtSigningKey,
        string[] expectedKeys)
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string fullPath = Path.Combine(repoRoot, relativeYamlPath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(fullPath), $"Missing host appsettings.yaml at '{fullPath}'.");

        IConfigurationRoot prodOverridden = new ConfigurationBuilder()
            .AddYamlFile(fullPath, optional: false, reloadOnChange: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:IsDevEnvironment"] = "false"
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecretGuard.ValidateOrThrow(prodOverridden, requireJwtSigningKey: requireJwtSigningKey));

        foreach (string key in expectedKeys)
        {
            Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        }

        // Hygiene: never leak raw sample secrets or connection strings.
        Assert.DoesNotContain(ProductionSecretGuard.SampleDevJwtSigningKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProductionSecretGuard.SampleInterServiceSecretKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("NpOn.Net-V2_Dragonfly", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=password", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("amqp://rabbitmq:password@", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateOrThrow_KubernetesCommonConfigSecretLeak_IsDetectedAndRejected()
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string k8sManifestPath = Path.Combine(repoRoot, "Kubernetes", "04-npon-apps", "common-config-secret.yaml");
        Assert.True(File.Exists(k8sManifestPath), $"Missing K8s manifest at '{k8sManifestPath}'.");

        string yamlText = File.ReadAllText(k8sManifestPath);
        Assert.Contains("App__IsDevEnvironment: \"false\"", yamlText, StringComparison.Ordinal);

        // Parse double-underscore K8s keys from the manifest into IConfiguration.
        var extracted = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawLine in yamlText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.StartsWith('#') || !line.Contains(':'))
                continue;

            int colonIdx = line.IndexOf(':');
            string k = line[..colonIdx].Trim();
            string v = line[(colonIdx + 1)..].Trim().Trim('"');
            if (k.Contains("__", StringComparison.Ordinal))
            {
                extracted[k.Replace("__", ":", StringComparison.Ordinal)] = v;
            }
        }

        IConfigurationRoot k8sConfig = BuildConfig(extracted);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecretGuard.ValidateOrThrow(k8sConfig, requireJwtSigningKey: false));

        Assert.Contains("Auth:Jwt:SigningKey", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProductionSecretGuard.SampleDevJwtSigningKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateOrThrow_StrongPasswordsContainingPasswordSubstring_MustNotTriggerFalsePositive()
    {
        // Gap 5 regression check: "password" as substring in strong prod credentials must pass.
        IConfigurationRoot config = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["Auth:Jwt:SigningKey"] = StrongJwtSigningKey,
            ["InterService:AuthMode"] = "Jwt",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["Databases:Redis:Enabled"] = "true",
            ["Databases:Redis:ConnectionString"] = $"redis.prod:6379,user=default,password={StrongPasswordWithSubstring}",
            ["Databases:Postgres:Enabled"] = "true",
            ["Databases:Postgres:ConnectionString"] = $"Host=pg.prod;Port=5432;Username=npon_app;Password={StrongPasswordWithSubstring};Database=account;",
            ["Messaging:RabbitMq:Enabled"] = "true",
            ["Messaging:RabbitMq:ConnectionString"] = $"amqps://prod_user:{StrongPasswordWithSubstring}@mq.prod:5671/",
            ["Messaging:Kafka:Enabled"] = "true",
            ["Messaging:Kafka:Sasl:Username"] = "prod_kafka_user",
            ["Messaging:Kafka:Sasl:Password"] = StrongPasswordWithSubstring
        });

        IReadOnlyList<string> failures = ProductionSecretGuard.Validate(config, requireJwtSigningKey: true);
        Assert.Empty(failures);
        ProductionSecretGuard.ValidateOrThrow(config, requireJwtSigningKey: true);
    }

    [Theory]
    [InlineData("Controllers/NpOn.SSO/appsettings.yaml", true)]
    [InlineData("MicroServices/Account/Service/NpOn.AccountService/appsettings.yaml", true)]
    [InlineData("MicroServices/Query/Service/NpOn.QueryService/appsettings.yaml", false)]
    [InlineData("MicroServices/Tracker/Service/NpOn.TrackerService/appsettings.yaml", false)]
    public void DevMode_DefaultAppsettingsYaml_WithIsDevEnvironmentTrue_SucceedsSeamlessly(
        string relativeYamlPath,
        bool requireJwtSigningKey)
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string fullPath = Path.Combine(repoRoot, relativeYamlPath.Replace('/', Path.DirectorySeparatorChar));

        IConfigurationRoot devConfig = new ConfigurationBuilder()
            .AddYamlFile(fullPath, optional: false, reloadOnChange: false)
            .Build();

        Assert.True(ProductionSecretGuard.ResolveIsDevEnvironment(devConfig));
        Assert.Empty(ProductionSecretGuard.Validate(devConfig, requireJwtSigningKey: requireJwtSigningKey));
        ProductionSecretGuard.ValidateOrThrow(devConfig, requireJwtSigningKey: requireJwtSigningKey);

        var guardServices = new ServiceCollection();
        guardServices.AddNpOnProductionSecretGuard(devConfig, requireJwtSigningKey: requireJwtSigningKey);

        var fluentServices = new ServiceCollection();
        if (requireJwtSigningKey)
        {
            fluentServices.AddNpOnHttpEdge(devConfig);
        }
        else
        {
            fluentServices.AddNpOnGrpcWorker(devConfig);
        }
    }

    [Fact]
    public void FluentHostingExtensions_ProductionMode_AcceptsStrongSecretsAndRejectsDefaults()
    {
        IConfigurationRoot strongEdgeConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["Auth:Jwt:SigningKey"] = StrongJwtSigningKey,
            ["InterService:AuthMode"] = "Jwt",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["Databases:Postgres:Enabled"] = "true",
            ["Databases:Postgres:ConnectionString"] = $"Host=pg.prod;Port=5432;Username=npon_app;Password={StrongPasswordWithSubstring};Database=account;"
        });

        IConfigurationRoot strongWorkerConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:AuthMode"] = "Jwt",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["Databases:Redis:Enabled"] = "true",
            ["Databases:Redis:ConnectionString"] = $"redis.prod:6379,user=default,password={StrongPasswordWithSubstring}"
        });

        IConfigurationRoot strongMtlsConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:AuthMode"] = "Mtls",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret,
            ["InterService:Certificate:Client:Password"] = StrongCertPassword,
            ["InterService:Certificate:Server:Password"] = StrongCertPassword
        });

        // Success paths
        new ServiceCollection().AddNpOnProductionSecretGuard(strongEdgeConfig, requireJwtSigningKey: true);
        new ServiceCollection().AddNpOnProductionSecretGuard(strongMtlsConfig, requireJwtSigningKey: false);
        new ServiceCollection().AddNpOnHttpEdge(strongEdgeConfig);
        new ServiceCollection().AddNpOnGrpcWorker(strongWorkerConfig);

        // Failure paths
        IConfigurationRoot weakEdgeConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret
            // Missing Auth:Jwt:SigningKey required by AddNpOnHttpEdge
        });

        IConfigurationRoot weakWorkerConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["InterService:Jwt:SecretKey"] = ProductionSecretGuard.SampleInterServiceSecretKey
        });

        var edgeEx = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddNpOnHttpEdge(weakEdgeConfig));
        Assert.Contains("Auth:Jwt:SigningKey", edgeEx.Message, StringComparison.Ordinal);

        var workerEx = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddNpOnGrpcWorker(weakWorkerConfig));
        Assert.Contains("InterService:Jwt:SecretKey", workerEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProductionSecretGuard.SampleInterServiceSecretKey, workerEx.Message, StringComparison.Ordinal);

        // AccountService (gRPC worker that issues user JWTs) must also require Auth:Jwt:SigningKey.
        IConfigurationRoot accountWorkerMissingJwtKeyConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["App:IsDevEnvironment"] = "false",
            ["App:Name"] = "AccountService",
            ["InterService:Jwt:SecretKey"] = StrongInterServiceSecret
        });

        var accountWorkerEx = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddNpOnGrpcWorker(accountWorkerMissingJwtKeyConfig));
        Assert.Contains("Auth:Jwt:SigningKey", accountWorkerEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommonProgram_BuildHost_EnforcesGuardWithoutBlockingOnKestrel()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "NpOnSecretGuardHostTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            // 1. Production mode with strong secrets succeeds on both Edge (UseControllers=true) and Worker (UseControllers=false).
            string prodStrongDir = Path.Combine(tempRoot, "prod-strong");
            Directory.CreateDirectory(prodStrongDir);
            await File.WriteAllTextAsync(Path.Combine(prodStrongDir, "appsettings.yaml"), $$"""
                App:
                  Name: TestProdHost
                  IsDevEnvironment: false
                Host:
                  Domain: "http://127.0.0.1"
                  Port: 0
                Grpc:
                  StandardMode: false
                InterService:
                  Jwt:
                    SecretKey: "{{StrongInterServiceSecret}}"
                Auth:
                  Jwt:
                    SigningKey: "{{StrongJwtSigningKey}}"
                Databases:
                  Redis:
                    Enabled: true
                    ConnectionString: "redis.prod:6379,user=default,password={{StrongPasswordWithSubstring}}"
                """, Encoding.UTF8);

            var prodEdgeProgram = new TestEdgeCommonProgram(["--contentRoot", prodStrongDir]);
            await using (WebApplication edgeApp = prodEdgeProgram.BuildHostForTest())
            {
                Assert.NotNull(edgeApp);
            }

            var prodWorkerProgram = new TestWorkerCommonProgram(["--contentRoot", prodStrongDir]);
            await using (WebApplication workerApp = prodWorkerProgram.BuildHostForTest())
            {
                Assert.NotNull(workerApp);
            }

            // 2. Local dev mode (App:IsDevEnvironment: true) with all default dev secrets succeeds cleanly.
            string devDefaultDir = Path.Combine(tempRoot, "dev-default");
            Directory.CreateDirectory(devDefaultDir);
            await File.WriteAllTextAsync(Path.Combine(devDefaultDir, "appsettings.yaml"), $$"""
                App:
                  Name: TestDevHost
                  IsDevEnvironment: true
                Host:
                  Domain: "http://127.0.0.1"
                  Port: 0
                Grpc:
                  StandardMode: false
                InterService:
                  Jwt:
                    SecretKey: "{{ProductionSecretGuard.SampleInterServiceSecretKey}}"
                Auth:
                  Jwt:
                    SigningKey: "{{ProductionSecretGuard.SampleDevJwtSigningKey}}"
                Databases:
                  Postgres:
                    Enabled: true
                    ConnectionString: "Host=localhost;Port=5432;Username=postgres;Password=password;Database=account;"
                  Redis:
                    Enabled: true
                    ConnectionString: "localhost:6379,user=default,password=NpOn.Net-V2_Dragonfly"
                """, Encoding.UTF8);

            var devEdgeProgram = new TestEdgeCommonProgram(["--contentRoot", devDefaultDir]);
            await using (WebApplication devApp = devEdgeProgram.BuildHostForTest())
            {
                Assert.NotNull(devApp);
            }

            // 3. Production mode (App:IsDevEnvironment: false) with default dev secrets fails fast before binding Kestrel.
            string prodFailDir = Path.Combine(tempRoot, "prod-fail");
            Directory.CreateDirectory(prodFailDir);
            await File.WriteAllTextAsync(Path.Combine(prodFailDir, "appsettings.yaml"), $$"""
                App:
                  Name: TestProdFailHost
                  IsDevEnvironment: false
                Host:
                  Domain: "http://127.0.0.1"
                  Port: 0
                Grpc:
                  StandardMode: false
                InterService:
                  Jwt:
                    SecretKey: "{{ProductionSecretGuard.SampleInterServiceSecretKey}}"
                Auth:
                  Jwt:
                    SigningKey: "{{ProductionSecretGuard.SampleDevJwtSigningKey}}"
                Databases:
                  Postgres:
                    Enabled: true
                    ConnectionString: "Host=localhost;Port=5432;Username=postgres;Password=password;Database=account;"
                """, Encoding.UTF8);

            var failingProgram = new TestEdgeCommonProgram(["--contentRoot", prodFailDir]);
            var ex = Assert.Throws<InvalidOperationException>(() => failingProgram.BuildHostForTest());
            Assert.Contains("InterService:Jwt:SecretKey", ex.Message, StringComparison.Ordinal);
            Assert.Contains("Auth:Jwt:SigningKey", ex.Message, StringComparison.Ordinal);
            Assert.Contains("Databases:Postgres:ConnectionString", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(ProductionSecretGuard.SampleInterServiceSecretKey, ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(ProductionSecretGuard.SampleDevJwtSigningKey, ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Password=password", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup
            }
        }
    }

    [Fact]
    public void NonBreakingV2Guardrail_TargetFrameworkAndLegacyNamespacesRemainIntact()
    {
        // TargetFramework remains net10.0 across Core, Platform, and DataProviders.
        Type[] coreAndPlatformTypes =
        [
            typeof(EApplicationConfiguration),
            typeof(CommonProgram),
            typeof(HttpCommonProgram),
            typeof(HttpEdgeProgram),
            typeof(GrpcWorkerProgram),
            typeof(HostingFluentExtensions),
            typeof(ProductionSecretGuard),
            typeof(UseTokenValidatorExtensions),
            typeof(PostgresDriver),
            typeof(PostgresServiceCollectionExtensions),
            typeof(AddGrpcServiceCollectionExtensions),
            typeof(TrackerLogAppExtensions)
        ];

        foreach (Type type in coreAndPlatformTypes)
        {
            var tfm = type.Assembly
                .GetCustomAttributes(typeof(TargetFrameworkAttribute), inherit: false)
                .OfType<TargetFrameworkAttribute>()
                .FirstOrDefault();
            Assert.NotNull(tfm);
            Assert.Equal(".NETCoreApp,Version=v10.0", tfm!.FrameworkName);
        }

        // Verify v2.0 namespaces and public test seams remain unbroken.
        Assert.Equal("Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse",
            typeof(UseTokenValidatorExtensions).Namespace);
        Assert.Equal("Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse",
            typeof(INpOnJwtSecurityBuilder).Namespace);
        Assert.Equal("Common.Applications.NpOn.CommonApplication",
            typeof(CommonProgram).Namespace);
        Assert.Equal("Common.Applications.NpOn.CommonHttpApplication",
            typeof(HttpCommonProgram).Namespace);
        Assert.Equal("Common.Applications.NpOn.CommonHttpApplication",
            typeof(HttpEdgeProgram).Namespace);
        Assert.Equal("Common.Infrastructures.NpOn.PostgresExtCm.Connections",
            typeof(PostgresDriver).Namespace);
        Assert.Equal("Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse",
            typeof(PostgresServiceCollectionExtensions).Namespace);
        Assert.Equal("Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse",
            typeof(AddGrpcServiceCollectionExtensions).Namespace);
        Assert.Equal("Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse",
            typeof(TrackerLogAppExtensions).Namespace);

        Assert.Equal("auth-strict", CommonProgram.RateLimitPolicyAuthStrict);
        Assert.Equal("api-default", CommonProgram.RateLimitPolicyApiDefault);
    }

    private static IConfigurationRoot BuildConfig(IDictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "NpOn.SecretGuard.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestEdgeCommonProgram(string[] args) : CommonProgram(args)
    {
        protected override bool UseControllers => true;

        public WebApplication BuildHostForTest() => BuildHost(Args);

        protected override Task ConfigureServices(IServiceCollection services)
        {
            services.AddControllers();
            return Task.CompletedTask;
        }

        protected override Task ConfigurePipeline(WebApplication app) => Task.CompletedTask;
    }

    private sealed class TestWorkerCommonProgram(string[] args) : GrpcWorkerProgram(args)
    {
        public WebApplication BuildHostForTest() => BuildHost(Args);

        protected override Task ConfigureServices(IServiceCollection services) => Task.CompletedTask;

        protected override Task ConfigurePipeline(WebApplication app) => Task.CompletedTask;
    }
}
