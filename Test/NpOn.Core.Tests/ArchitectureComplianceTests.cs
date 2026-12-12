using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.ServiceModel;
using System.Text.RegularExpressions;
using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Extensions.NpOn.Saga;
using Controllers.NpOn.SSO.Controllers;
using Controllers.NpOn.SSO.InterfaceGrpcControllers;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Query.Service.NpOn.QueryService.Services;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NpOn.Core.Tests.Infrastructure;
using ProtoBuf;
using Xunit;

namespace NpOn.Core.Tests;

public class ArchitectureComplianceTests
{
    private static readonly string[] DisallowedControllerDbTokens =
    [
        "Npgsql", "SqlConnection", "MySqlConnector", "MySqlConnection",
        "ClickHouse", "Cassandra", "MongoDB.Driver", "DuckDB",
        "Sqlite", "YugaByte", "Elastic", "Neo4j", "Minio", "StackExchange.Redis",
        "NpOn.Data", "NpOn.Data.Postgres", "NpOn.Data.Cassandra", "NpOn.Data.ClickHouse",
        "NpOn.Data.DuckDb", "NpOn.Data.Mssql", "NpOn.Data.MySql", "NpOn.Data.MongoDb",
        "NpOn.Data.Redis", "NpOn.Data.ElasticSearch", "NpOn.Data.Neo4j", "NpOn.Data.Sqlite",
        "NpOn.Data.YugaByte", "NpOn.Data.MinIo", "NpOn.GenericDbFactory",
        "PostgresFactory", "MssqlFactory", "CassandraFactory", "MySqlFactory",
        "ClickHouseFactory", "MongoDbFactory", "DuckDbFactory", "YugaByteFactory"
    ];

    [Fact]
    public void ReadModels_AcrossAllServices_MustInheritFromNpOnBaseGrpcObject()
    {
        Assembly[] readModelAssemblies =
        [
            typeof(AccountRModel).Assembly,
            typeof(TblFldRModel).Assembly,
            typeof(SystemLogRModel).Assembly
        ];

        var rmodelTypes = readModelAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("RModel", StringComparison.Ordinal))
            .ToList();

        Assert.True(rmodelTypes.Count >= 10, $"Expected >= 10 *RModel types across services, found {rmodelTypes.Count}.");

        foreach (var type in rmodelTypes)
        {
            Assert.True(
                typeof(NpOnBaseGrpcObject).IsAssignableFrom(type) ||
                typeof(Common.Extensions.NpOn.HandleFlow.BaseCtrl).IsAssignableFrom(type),
                $"{type.FullName} must inherit from NpOnBaseGrpcObject or BaseCtrl for zero-allocation IL mapper compatibility.");
        }
    }

    [Fact]
    public void ReadModels_FieldMapper_MustRegisterRequiredKeys()
    {
        var accountModel = new AccountRModel
        {
            Id = Guid.NewGuid(),
            UserName = "check_field_mapper",
            Password = "pwd"
        };
        accountModel.CreateDefaultFieldMapper();

        Assert.NotNull(accountModel.FieldMap);
        Assert.Equal("id", accountModel.FieldMap!["Id"]);
        Assert.Equal("username", accountModel.FieldMap["UserName"]);

        var loginModel = new AccountLoginRModel
        {
            AccountId = Guid.NewGuid(),
            UserName = "u",
            Password = "p",
            SessionId = "s",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default
        };
        loginModel.CreateDefaultFieldMapper();
        Assert.NotNull(loginModel.FieldMap);
        Assert.Equal("session_id", loginModel.FieldMap!["SessionId"]);

        var tblFldModel = new TblFldRModel();
        tblFldModel.CreateDefaultFieldMapper();
        Assert.NotNull(tblFldModel.FieldMap);
        Assert.Equal("tbl_code", tblFldModel.FieldMap!["TblMaterCode"]);

        var sysLogModel = new SystemLogRModel { Id = Guid.NewGuid() };
        sysLogModel.CreateDefaultFieldMapper();
        Assert.NotNull(sysLogModel.FieldMap);
    }

    [Fact]
    public void Controllers_NpOnSso_MustContainZeroDirectDatabaseDriverReferences()
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string controllersDir = Path.Combine(repoRoot, "Controllers");
        Assert.True(Directory.Exists(controllersDir), $"Controllers directory not found at {controllersDir}");

        var files = Directory.GetFiles(controllersDir, "*.*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string content = File.ReadAllText(file);
            foreach (string token in DisallowedControllerDbTokens)
            {
                bool hit = Regex.IsMatch(content, $@"\b{Regex.Escape(token)}\b");
                Assert.False(hit, $"Layer violation in '{file}': forbidden DB driver/factory reference '{token}'.");
            }
        }
    }

    [Fact]
    public void AllCsprojFiles_MustObeyCentralPackageManagement_ZeroVersionAttributes()
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        var csprojFiles = Directory.GetFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(csprojFiles);

        var versionAttrRegex = new Regex(@"<PackageReference[^>]*\bVersion\s*=", RegexOptions.IgnoreCase);
        foreach (string csproj in csprojFiles)
        {
            string xml = File.ReadAllText(csproj);
            Assert.False(
                versionAttrRegex.IsMatch(xml),
                $"CPM violation in '{csproj}': <PackageReference> must never specify Version=\"...\".");
        }
    }

    [Fact]
    public void CodeFirstGrpcEndpoints_MustHaveServiceContracts_ZeroMapperly_ZeroManualProtoMappers_AndAutoExportProto()
    {
        // 1. All pure Code-First gRPC endpoints implement [ServiceContract] interfaces
        (Type ServiceType, Type ContractInterface)[] codeFirstPairs =
        [
            (typeof(AccountController), typeof(IAccountGrpcController)),
            (typeof(AuthenticationService), typeof(IAuthenticationService)),
            (typeof(AccountInfoService), typeof(IAccountInfoService)),
            (typeof(AccountGroupService), typeof(IAccountGroupService)),
            (typeof(AccountPermissionService), typeof(IAccountPermissionService)),
            (typeof(FldMasterService), typeof(IFldMasterService)),
            (typeof(TrackerLogService), typeof(ITrackerLogService))
        ];

        foreach (var (serviceType, contractInterface) in codeFirstPairs)
        {
            Assert.True(serviceType.IsClass, $"{serviceType.Name} must be a concrete service class.");
            Assert.True(contractInterface.IsInterface, $"{contractInterface.Name} must be an interface.");
            Assert.True(
                contractInterface.IsAssignableFrom(serviceType),
                $"{serviceType.Name} must implement Code-First contract {contractInterface.Name}.");
            Assert.NotNull(contractInterface.GetCustomAttribute<ServiceContractAttribute>());

            // Verify standalone Proto3 schema auto-generates cleanly from Code-First contract
            string generatedProto = AutoGenerateGrpcProtoExtensions.GenerateStandaloneProtoSchema(contractInterface);
            Assert.Contains("syntax = \"proto3\";", generatedProto, StringComparison.Ordinal);
            Assert.DoesNotContain("import \"protobuf-net/bcl.proto\";", generatedProto, StringComparison.Ordinal);
            Assert.Contains("service ", generatedProto, StringComparison.Ordinal);
        }

        // 2. Zero Riok.Mapperly references, zero manual *ProtoMapper.cs / *ProtoGrpcService*.cs, zero NpOn.*.Proto packages
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        Assert.False(
            Directory.Exists(Path.Combine(repoRoot, "Protos")),
            "Manual Schema-First Protos/ directory must not exist in pure Code-First architecture.");

        var sourceAndProjectFiles = Directory.GetFiles(repoRoot, "*.*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                         p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                         p.EndsWith("Directory.Packages.props", StringComparison.OrdinalIgnoreCase)) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(sourceAndProjectFiles);

        foreach (string file in sourceAndProjectFiles)
        {
            string fileName = Path.GetFileName(file);
            Assert.False(
                fileName.EndsWith("ProtoMapper.cs", StringComparison.OrdinalIgnoreCase),
                $"Manual ProtoMapper file must not exist: '{file}'.");
            Assert.False(
                fileName.Contains("ProtoGrpcService", StringComparison.OrdinalIgnoreCase),
                $"Manual Schema-First ProtoGrpcService file must not exist: '{file}'.");

            if (file.EndsWith("ArchitectureComplianceTests.cs", StringComparison.OrdinalIgnoreCase))
                continue;

            string content = File.ReadAllText(file);
            Assert.False(
                Regex.IsMatch(content, @"\bRiok\.Mapperly\b"),
                $"Forbidden Riok.Mapperly reference found in '{file}'.");
            Assert.False(
                Regex.IsMatch(content, @"\bNpOn\.(Account|Query|Sso|Tracker)\.Proto\b"),
                $"Forbidden manual Schema-First package reference NpOn.*.Proto found in '{file}'.");
        }
    }

    [Fact]
    public void SagaAndErrorEnums_MustHaveEnglishDisplayAttributes()
    {
        Type[] strictSagaEnums =
        [
            typeof(ESagaOutboxStatus),
            typeof(ESagaDeadLetterStatus),
            typeof(EMergeClassification),
            typeof(ESagaMergeSemantics),
            typeof(ESagaMaskMode),
            typeof(ESagaMergeRule)
        ];

        foreach (var enumType in strictSagaEnums)
        {
            foreach (var field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var display = field.GetCustomAttribute<DisplayAttribute>();
                Assert.NotNull(display);
                Assert.False(string.IsNullOrWhiteSpace(display!.Name), $"{enumType.Name}.{field.Name} [Display(Name=...)] must not be empty.");
                Assert.True(display.Name!.All(ch => ch <= 127), $"{enumType.Name}.{field.Name} Display.Name '{display.Name}' must be ASCII English.");
            }
        }

        string[] requiredErrorCodeDisplayFields =
        [
            nameof(EErrorCode.ConcurrencyConflict),
            nameof(EErrorCode.BrokerUnavailable),
            nameof(EErrorCode.OutboxStaleClaimRecovered),
            nameof(EErrorCode.OutboxRelayMaxRetriesExceeded),
            nameof(EErrorCode.ReconciliationDivergence),
            nameof(EErrorCode.AuditSinkPartialFailure),
            nameof(EErrorCode.InboxCausalityGapDeadLetter),
            nameof(EErrorCode.OutboxRelayTransientFailure)
        ];
        foreach (string name in requiredErrorCodeDisplayFields)
        {
            var display = typeof(EErrorCode).GetField(name)!.GetCustomAttribute<DisplayAttribute>();
            Assert.NotNull(display);
            Assert.False(string.IsNullOrWhiteSpace(display!.Name));
            Assert.True(display.Name!.All(ch => ch <= 127));
        }

        foreach (var field in typeof(EErrorCode).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var display = field.GetCustomAttribute<DisplayAttribute>();
            Assert.NotNull(display);
            Assert.False(string.IsNullOrWhiteSpace(display!.Name), $"EErrorCode.{field.Name} Display.Name must not be empty.");
            Assert.True(display.Name!.All(ch => ch <= 127), $"EErrorCode.{field.Name} Display.Name must be ASCII English.");
        }
    }

    [Fact]
    public void BulkSyncQueriesRModel_PreservesBaseQueryRModelInheritance_And_ProtobufRoundTrip()
    {
        Assert.True(typeof(BaseQueryRModel).IsAssignableFrom(typeof(BulkSyncQueriesRModel)));

        var original = new BulkSyncQueriesRModel
        {
            SyncedCount = 42,
            DeployVersion = "v2.1.0",
            BroadcastReceivers = 5
        };

        using var ms = new MemoryStream();
        Serializer.Serialize(ms, original);
        ms.Position = 0;

        var roundTripped = Serializer.Deserialize<BulkSyncQueriesRModel>(ms);
        Assert.NotNull(roundTripped);
        Assert.Equal(42, roundTripped.SyncedCount);
        Assert.Equal("v2.1.0", roundTripped.DeployVersion);
        Assert.Equal(5, roundTripped.BroadcastReceivers);

        ms.Position = 0;
        var polyRoundTripped = Assert.IsType<BulkSyncQueriesRModel>(Serializer.Deserialize<BaseQueryRModel>(ms));
        Assert.Equal(42, polyRoundTripped.SyncedCount);
        Assert.Equal("v2.1.0", polyRoundTripped.DeployVersion);
        Assert.Equal(5, polyRoundTripped.BroadcastReceivers);
    }

    [Fact]
    public void CommonSixGroupArchitecture_EnforcesStrictDagAndZeroFatDependencies()
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string commonDir = Path.Combine(repoRoot, "Common");
        Assert.True(Directory.Exists(commonDir));

        string[] allowedAspNetCorePackages =
        [
            "NpOn.Grpc",
            "NpOn.Hosting.AspNetCore",
            "NpOn.Observability.Tracker",
            "NpOn.Security.Jwt"
        ];

        var commonCsprojs = Directory.GetFiles(commonDir, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(30, commonCsprojs.Count);

        foreach (string csproj in commonCsprojs)
        {
            string xml = File.ReadAllText(csproj);
            string projectName = Path.GetFileNameWithoutExtension(csproj);
            string normalizedRel = Path.GetRelativePath(repoRoot, csproj).Replace('\\', '/');

            Assert.DoesNotMatch(@"Sdk\s*=\s*""Microsoft\.NET\.Sdk\.Web""", xml);

            if (Regex.IsMatch(xml, @"FrameworkReference\s+Include\s*=\s*""Microsoft\.AspNetCore\.App"""))
            {
                Assert.Contains(projectName, allowedAspNetCorePackages);
            }

            Assert.False(
                xml.Contains("MicroServices", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(xml, @"Include\s*=\s*""NpOn\.(AccountEnum|ShareAccountConstant|AccountService|IAccountService|QueryService|IQueryService|TrackerEnum|TrackerConstant|TrackerService|ITrackerService|Tracker2WayService)[^""]*"""),
                $"Reverse dependency violation in '{normalizedRel}': Common must not reference MicroServices.");

            if (normalizedRel.StartsWith("Common/Data/", StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotMatch(@"Include\s*=\s*""(Grpc\.|protobuf-net)[^""]*""", xml);
            }

            if (string.Equals(projectName, "NpOn.Saga", StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotMatch(@"Include\s*=\s*""(Npgsql|ClickHouse\.Client|RabbitMQ\.Client|NpOn\.Data\.Postgres|NpOn\.Data\.ClickHouse|NpOn\.Messaging\.RabbitMq)""", xml);
            }
        }

        var allRepoFiles = Directory.GetFiles(repoRoot, "*.*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (string file in allRepoFiles)
        {
            if (file.EndsWith("ArchitectureComplianceTests.cs", StringComparison.OrdinalIgnoreCase))
                continue;

            string content = File.ReadAllText(file);
            Assert.False(
                Regex.IsMatch(content, @"\bNpOn\.GenericDbFactory\b"),
                $"Legacy fat dependency reference 'NpOn.GenericDbFactory' remains in '{file}'.");
        }
    }

    [Fact]
    public void AddNpOnData_FluentRegistry_RegistersSelectedProvidersAndThrowsOnUnregistered()
    {
        var services = new ServiceCollection();
        services.AddNpOnData()
            .AddPostgres("Host=localhost;Port=5432;Database=account;Username=postgres;Password=password;")
            .AddClickHouse("Host=localhost;Port=8123;Database=np_on_db;User=default;Password=password;");

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var registry = sp.GetRequiredService<INpOnDbFactoryRegistry>();
        Assert.True(registry.IsRegistered(EDb.Postgres));
        Assert.True(registry.IsRegistered(EDb.ClickHouse));
        Assert.False(registry.IsRegistered(EDb.Mssql));
        Assert.Contains(EDb.Postgres, registry.RegisteredProviders);
        Assert.Contains(EDb.ClickHouse, registry.RegisteredProviders);

        Assert.Throws<NotSupportedException>(() =>
            registry.CreateFactoryWrapper(EDb.Mssql, "Server=localhost;Database=master;User Id=sa;Password=pwd;"));
    }

    [Fact]
    public void AddNpOnSaga_FluentSplitRegistrations_RegisterOutboxSinksAndWorkerCleanly()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);

        services.AddNpOnSaga()
            .UsePostgresOutbox()
            .UsePostgresDeltaAudit()
            .UseClickHouseBinaryAudit();

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var outboxStore = sp.GetRequiredService<ISagaOutboxStore>();
        Assert.IsType<PostgresSagaOutboxStore>(outboxStore);

        var sinks = sp.GetServices<ISagaAuditSink>().ToArray();
        Assert.Contains(sinks, static s => s is PostgresSagaAuditSink);
        Assert.Contains(sinks, static s => s is ClickHouseSagaAuditSink);

        var worker = sp.GetRequiredService<SagaAuditFlushWorker>();
        Assert.NotNull(worker);
    }

    [Fact]
    public void AddNpOnJwtSecurity_FluentInvertedClients_RegisterAsTransientWithoutAccountServiceRefs()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddHttpContextAccessor();
        services.AddSingleton<IActionDescriptorCollectionProvider, EmptyActionDescriptorCollectionProvider>();

        services.AddNpOnJwtSecurity()
            .AddSessionClient<StubAuthenticationSessionClient>()
            .AddPermissionSyncClient<StubPermissionControllerSyncClient>();

        var sessionDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IAuthenticationSessionClient));
        var syncDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IPermissionControllerSyncClient));
        Assert.Equal(ServiceLifetime.Transient, sessionDescriptor.Lifetime);
        Assert.Equal(ServiceLifetime.Transient, syncDescriptor.Lifetime);

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        Assert.IsType<StubAuthenticationSessionClient>(sp.GetRequiredService<IAuthenticationSessionClient>());
        Assert.IsType<StubPermissionControllerSyncClient>(sp.GetRequiredService<IPermissionControllerSyncClient>());
        Assert.NotNull(sp.GetRequiredService<AuthenService>());
        Assert.NotNull(sp.GetRequiredService<ContextService>());
    }

    private sealed class StubAuthenticationSessionClient : IAuthenticationSessionClient
    {
        public Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(string sessionId, CancellationToken cancellationToken = default)
            => Task.FromResult<AuthenticatedUserInfo?>(null);

        public Task<bool> CheckLogonPermissionExceptionControllersAsync(string accountId, string controllerCode, bool isHasBasePermission, CancellationToken cancellationToken = default)
            => Task.FromResult(isHasBasePermission);
    }

    private sealed class StubPermissionControllerSyncClient : IPermissionControllerSyncClient
    {
        public Task<PermissionSyncResult> SyncPermissionWithControllerAsync(IReadOnlyList<ControllerPermissionDescriptor> items, CancellationToken cancellationToken = default)
            => Task.FromResult(new PermissionSyncResult(true, []));

        public Task<PermissionSyncResult> ClearOldControllersVersionAsync(string hostCode, string versionId, CancellationToken cancellationToken = default)
            => Task.FromResult(new PermissionSyncResult(true, []));
    }

    private sealed class EmptyActionDescriptorCollectionProvider : IActionDescriptorCollectionProvider
    {
        public ActionDescriptorCollection ActionDescriptors { get; } = new(Array.Empty<ActionDescriptor>(), 1);
    }
}
