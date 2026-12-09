using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Controllers.NpOn.SSO.Controllers;
using Controllers.NpOn.SSO.Services;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.General.Contract.NpOn.GeneralServiceReadModel;
using MicroServices.General.Contract.NpOn.GeneralServiceReadModel.ReadModels;
using MicroServices.General.Service.NpOn.GeneralService.Services;
using MicroServices.Migration.Service.NpOn.MigrationService.Services;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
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
        "Sqlite", "YugaByte", "Elastic", "Neo4j",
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

        var csFiles = Directory.GetFiles(controllersDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(csFiles);

        foreach (string file in csFiles)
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
    public void DualGrpcEndpoints_SchemaFirstAndCodeFirst_MustAllRemainIntact()
    {
        // SSO Gateway dual endpoints
        Assert.True(typeof(SsoAccountProtoGrpcService).IsClass);
        Assert.True(typeof(AccountController).IsClass);

        // AccountService 4 dual gRPC pairs
        Assert.True(typeof(AuthenticationProtoGrpcService).IsClass);
        Assert.True(typeof(AuthenticationService).IsClass);
        Assert.True(typeof(AccountInfoProtoGrpcService).IsClass);
        Assert.True(typeof(AccountInfoService).IsClass);
        Assert.True(typeof(AccountGroupProtoGrpcService).IsClass);
        Assert.True(typeof(AccountGroupService).IsClass);
        Assert.True(typeof(AccountPermissionProtoGrpcService).IsClass);
        Assert.True(typeof(AccountPermissionService).IsClass);

        // GeneralService, TrackerService, MigrationService dual gRPC pairs
        Assert.True(typeof(FldMasterProtoGrpcService).IsClass);
        Assert.True(typeof(FldMasterService).IsClass);
        Assert.True(typeof(TrackerLogProtoGrpcService).IsClass);
        Assert.True(typeof(TrackerLogService).IsClass);
        Assert.True(typeof(CassandraMigrationProtoGrpcService).IsClass);
        Assert.True(typeof(CassandraMigration).IsClass);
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
    public void BulkSyncQueriesRModel_PreservesBaseGeneralRModelInheritance_And_ProtobufRoundTrip()
    {
        Assert.True(typeof(BaseGeneralRModel).IsAssignableFrom(typeof(BulkSyncQueriesRModel)));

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
        var polyRoundTripped = Assert.IsType<BulkSyncQueriesRModel>(Serializer.Deserialize<BaseGeneralRModel>(ms));
        Assert.Equal(42, polyRoundTripped.SyncedCount);
        Assert.Equal("v2.1.0", polyRoundTripped.DeployVersion);
        Assert.Equal(5, polyRoundTripped.BroadcastReceivers);
    }
}
