using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Common.Infrastructures.DbFactories.NpOn.ElasticSearchFactory;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.Neo4JExtCm.Connections;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.RedisExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;
using QueryContractExecutionCommand = MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries.TblFldExecutionCommand;
using QueryContractTblFldRModel = MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels.TblFldRModel;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Query.Service.NpOn.QueryService.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NpOn.Core.Tests.Infrastructure;
using ProtoBuf.Grpc.Client;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

[Collection("DriverGcBenchmarks")]
[Trait("Category", "Integration")]
[Trait("Category", "AccountDbParity")]
public sealed class AccountAllDbParityTests(ITestOutputHelper output)
{
    private static readonly string[] All32AccountQueryCodes =
    [
        "account_insert",
        "account_get_by_id",
        "account_get_by_ids",
        "account_get_by_username_or_phone_number_or_email",
        "account_get_by_username_and_password",
        "account_update_status",
        "account_update_password",
        "account_search",
        "account_info_upsert",
        "account_info_active_get_by_id",
        "account_info_active_get_by_ids",
        "account_address_upsert",
        "account_addresses_get_by_ids",
        "account_addresses_default_get_by_account_ids",
        "account_login_upsert",
        "account_login_info_get_by_session_id",
        "account_login_info_get_by_refresh_token",
        "account_login_logout_by_session_id",
        "account_login_hist_insert",
        "account_group_upsert",
        "account_group_get_by_group_ids",
        "account_group_delete_member",
        "account_permission_controller_upsert",
        "account_permission_controller_get_by_codes",
        "account_exception_controller_delete_old_version_by_host_code",
        "account_permission_exception_upsert",
        "account_exception_controller_get_by_account_id",
        "account_exception_controller_get_by_account_id_and_controller_codes",
        "account_group_permission_get_list_code_by_group_ids",
        "account_login_info_to_hist",
        "account_permission_exception_delete_orphaned",
        "account_permission_exception_reconcile"
    ];

    private static readonly EDb[] All13QueryableEngines =
    [
        EDb.Cassandra,
        EDb.ScyllaDb,
        EDb.Postgres,
        EDb.MongoDb,
        EDb.Mssql,
        EDb.Redis,
        EDb.ElasticSearch,
        EDb.YugaBytePg,
        EDb.ClickHouse,
        EDb.MySql,
        EDb.Neo4J,
        EDb.Sqlite,
        EDb.DuckDb
    ];

    public sealed record AccountParityStressMetrics(
        EDb Engine,
        int Threads,
        int TotalOps,
        int SuccessOps,
        int ErrorOps,
        double ElapsedMs,
        double ThroughputOpsPerSec,
        double MeanLatencyMs,
        double P50LatencyMs,
        double P95LatencyMs,
        double P99LatencyMs,
        double MaxLatencyMs,
        int Gen0Delta,
        int Gen1Delta,
        int Gen2Delta,
        long ManagedMemoryDeltaBytes);

    #region QueryService Resolution & Verification

    [Fact]
    public async Task QueryService_StrictCompositeLookup_And_GeneralQueries_LiveIntegration()
    {
        await using var resolver = await CreateLiveQueryClientAsync();
        IQueryCommandClient client = resolver.Client;

        // 1. Verify strict (Code, EDb) resolution across all 13 EDb engines x 32 Account operations (416 entries)
        int resolvedCount = 0;
        foreach (EDb engine in All13QueryableEngines)
        {
            foreach (string code in All32AccountQueryCodes)
            {
                CommonResponse<NpOnDbExecuteCommand?> lookup =
                    await client.GetExecCommandResultAsync(code, engine);
                Assert.True(
                    lookup.Status && lookup.Data != null && !string.IsNullOrWhiteSpace(lookup.Data.CommandText),
                    $"Query '{code}' for engine '{engine}' failed to resolve: {string.Join("; ", lookup.ErrorMessages ?? [])}");
                resolvedCount++;
            }
        }

        Assert.Equal(13 * 32, resolvedCount);

        // 2. Verify EDb.Unknown and missing (Code, EDb) fail explicitly (zero fallback)
        var unknownLookup = await client.GetExecCommandResultAsync("account_get_by_id", EDb.Unknown);
        Assert.False(unknownLookup.Status);
        Assert.Null(unknownLookup.Data);

        var missingLookup = await client.GetExecCommandResultAsync("nonexistent_account_query_xyz", EDb.Postgres);
        Assert.False(missingLookup.Status);
        Assert.Null(missingLookup.Data);

        // 3. Verify existing general & tracker queries remain intact
        foreach (string trkCode in new[]
                 {
                     "tracker_system_log_search_by_severity",
                     "tracker_system_log_search_by_trace",
                     "tracker_system_log_stats_by_minute"
                 })
        {
            var trkLookup = await client.GetExecCommandResultAsync(trkCode, EDb.ClickHouse);
            Assert.True(trkLookup.Status && trkLookup.Data != null,
                $"{trkCode} (ClickHouse) failed: {string.Join("; ", trkLookup.ErrorMessages ?? [])}");
        }

        var localesSearch = await client.GetExecCommandResultAsync("locales_search", EDb.Postgres);
        Assert.True(localesSearch.Status && localesSearch.Data != null,
            $"locales_search (Postgres) failed: {string.Join("; ", localesSearch.ErrorMessages ?? [])}");

        var formulaLookup = await client.GetExecCommandResultAsync("formula_config_get_by_codes", EDb.Postgres);
        Assert.True(formulaLookup.Status && formulaLookup.Data != null,
            $"formula_config_get_by_codes (Postgres) failed: {string.Join("; ", formulaLookup.ErrorMessages ?? [])}");

        var permGroupLookup = await client.GetExecCommandResultAsync("account_group_permission_get_list_code_by_group_ids", EDb.Postgres);
        Assert.True(permGroupLookup.Status && permGroupLookup.Data != null);
        Assert.Equal(EQueryAccessMode.ReadPrimary, permGroupLookup.Data!.AccessMode);

        var accInfoIdsLookup = await client.GetExecCommandResultAsync("account_info_active_get_by_ids", EDb.Postgres);
        Assert.True(accInfoIdsLookup.Status && accInfoIdsLookup.Data != null);
        Assert.Equal(EQueryAccessMode.ReadPrimary, accInfoIdsLookup.Data!.AccessMode);

        output.WriteLine($"[QUERY_SERVICE PARITY PASS] Verified all {resolvedCount} (Code, EDb) Account queries + strict rejection + Tracker/ReadPrimary queries.");
    }

    #endregion

    #region Per-EDb Functional & Multi-Threaded Stress Tests (13 Engines)

    [Fact]
    public async Task AccountParity_Sqlite_FunctionalAndStress()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"npon_account_parity_{Guid.NewGuid():N}.db");
        try
        {
            string connStr = $"Data Source={dbPath};Mode=ReadWriteCreate;Cache=Shared;";
            await using var factory = new SqliteFactoryWrapper(connStr, connectionNumber: 1, isUseCaching: false);
            await EnsureSqliteOrDuckDbSchemaAsync(factory, isDuckDb: false);
            await RunFullEngineSessionAsync(EDb.Sqlite, factory);
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task AccountParity_DuckDb_FunctionalAndStress()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"npon_account_parity_{Guid.NewGuid():N}.duckdb");
        try
        {
            string connStr = $"DataSource={dbPath}";
            await using var factory = new DuckDbFactoryWrapper(connStr, connectionNumber: 1, isUseCaching: false);
            await EnsureSqliteOrDuckDbSchemaAsync(factory, isDuckDb: true);
            await RunFullEngineSessionAsync(EDb.DuckDb, factory);
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
            try { if (File.Exists(dbPath + ".wal")) File.Delete(dbPath + ".wal"); } catch { }
        }
    }

    [Fact]
    public async Task AccountParity_Postgres_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_PG_CONN", LiveTestEndpoints.PostgresAccountConnStr);
        await using var factory = new PostgresFactoryWrapper(connStr, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.Postgres, factory);
    }

    [Fact]
    public async Task AccountParity_YugaBytePg_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_YB_CONN",
            "Host=127.0.0.1;Port=5433;Username=yugabyte;Password=yugabyte;Database=yugabyte;Maximum Pool Size=32;Timeout=10;");
        await using var factory = new YugaByteFactoryWrapper(connStr, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.YugaBytePg, factory);
    }

    [Fact]
    public async Task AccountParity_Mssql_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_MSSQL_CONN",
            "Server=127.0.0.1,1433;Database=npon_account;User Id=sa;Password=NpOn@Strong2026!;TrustServerCertificate=True;Encrypt=False;");
        await using var factory = new MssqlFactoryWrapper(connStr, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.Mssql, factory);
    }

    [Fact]
    public async Task AccountParity_MySql_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_MYSQL_CONN", LiveTestEndpoints.MySqlConnStr);
        await using var factory = new MySqlFactoryWrapper(connStr, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.MySql, factory);
    }

    [Fact]
    public async Task AccountParity_ClickHouse_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_CH_CONN", LiveTestEndpoints.ClickHouseConnStr);
        await using var factory = new ClickHouseFactoryWrapper(connStr, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.ClickHouse, factory);
    }

    [Fact]
    public async Task AccountParity_Cassandra_FunctionalAndStress()
    {
        string host = GetEnv("NPON_PARITY_CASS_HOST", "127.0.0.1");
        int port = GetEnvInt("NPON_PARITY_CASS_PORT", 9042);
        string ks = GetEnv("NPON_PARITY_CASS_KS", "npon_account");
        var opt = new CassandraConnectOption();
        opt.SetDbType(EDb.Cassandra)
            .SetConnectionString(host).SetPort<CassandraDriver>(port).SetContactAddresses([host]).SetKeyspace(ks);
        await using var factory = new CassandraFactoryWrapper(opt, connectionNumber: 4, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.Cassandra, factory);
    }

    [Fact]
    public async Task AccountParity_ScyllaDb_FunctionalAndStress()
    {
        string host = GetEnv("NPON_PARITY_SCYLLA_HOST", LiveTestEndpoints.ScyllaHost);
        int port = GetEnvInt("NPON_PARITY_SCYLLA_PORT", LiveTestEndpoints.ScyllaPort);
        string ks = GetEnv("NPON_PARITY_SCYLLA_KS", "npon_account");
        var opt = new CassandraConnectOption();
        opt.SetDbType(EDb.ScyllaDb)
            .SetConnectionString(host).SetPort<CassandraDriver>(port).SetContactAddresses([host]).SetKeyspace(ks);
        await using var factory = new CassandraFactoryWrapper(opt, connectionNumber: 4, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.ScyllaDb, factory);
    }

    [Fact]
    public async Task AccountParity_MongoDb_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_MONGO_CONN", LiveTestEndpoints.MongoConnStr);
        string dbName = GetEnv("NPON_PARITY_MONGO_DB", LiveTestEndpoints.MongoDatabase);
        await using var factory = new MongoDbFactoryWrapper(connStr, dbName, connectionNumber: 8, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.MongoDb, factory);
    }

    [Fact]
    public async Task AccountParity_ElasticSearch_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_ES_CONN", "http://127.0.0.1:9200");
        await using var factory = new ElasticSearchFactoryWrapper(connStr, connectionNumber: 4, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.ElasticSearch, factory);
    }

    [Fact]
    public async Task AccountParity_Redis_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_REDIS_CONN", "127.0.0.1:16379,abortConnect=false");
        await using var factory = new RedisFactoryWrapper(connStr, connectionNumber: 4, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.Redis, factory);
    }

    [Fact]
    public async Task AccountParity_Neo4J_FunctionalAndStress()
    {
        string connStr = GetEnv("NPON_PARITY_NEO4J_CONN", "bolt://127.0.0.1:7687");
        string dbName = GetEnv("NPON_PARITY_NEO4J_DB", "neo4j");
        await using var factory = new Neo4JFactoryWrapper(connStr, dbName, connectionNumber: 4, isUseCaching: false);
        await RunFullEngineSessionAsync(EDb.Neo4J, factory);
    }

    #endregion

    #region Core 32-Op Functional Suite & Multi-Threaded Stress Runner

    private async Task RunFullEngineSessionAsync(EDb engine, IDbFactoryWrapper factory)
    {
        Assert.Equal(engine, factory.GetDbType());

        await using var queryClientHandle = await CreateLiveQueryClientAsync();
        var executor = new AccountDbQueryExecutor(queryClientHandle.Client);

        // Phase A: All 32 Account Business Operations (Functional + Dynamic IL Emit ReadModel Parity)
        await ExecuteAll32AccountOperationsAsync(engine, factory, executor);

        // Phase B: Multi-Threaded Concurrent Read/Write Stress Test
        int threads = GetEnvInt("NPON_STRESS_THREADS", 16);
        int opsPerThread = GetEnvInt("NPON_STRESS_OPS_PER_THREAD", 25);
        int warmupOps = GetEnvInt("NPON_STRESS_WARMUP", 16);

        AccountParityStressMetrics metrics = await RunMultiThreadedStressAsync(
            engine, factory, executor, threads, opsPerThread, warmupOps);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[ACCOUNT_PARITY_STRESS] Engine={metrics.Engine} Threads={metrics.Threads} TotalOps={metrics.TotalOps} Success={metrics.SuccessOps} Errors={metrics.ErrorOps} " +
            $"ElapsedMs={metrics.ElapsedMs:F1} OpsPerSec={metrics.ThroughputOpsPerSec:F1} MeanMs={metrics.MeanLatencyMs:F2} P50Ms={metrics.P50LatencyMs:F2} " +
            $"P95Ms={metrics.P95LatencyMs:F2} P99Ms={metrics.P99LatencyMs:F2} MaxMs={metrics.MaxLatencyMs:F2} " +
            $"Gen0={metrics.Gen0Delta} Gen1={metrics.Gen1Delta} Gen2={metrics.Gen2Delta} MemDeltaBytes={metrics.ManagedMemoryDeltaBytes}"));

        Assert.Equal(0, metrics.ErrorOps);
        Assert.True(metrics.SuccessOps > 0);
    }

    private async Task ExecuteAll32AccountOperationsAsync(
        EDb engine,
        IDbFactoryWrapper factory,
        IAccountDbQueryExecutor executor)
    {
        var sw = Stopwatch.StartNew();
        string tag = Guid.NewGuid().ToString("N")[..8];
        Guid accountId = IndexerMode.CreateGuid();
        Guid accountId2 = IndexerMode.CreateGuid();
        Guid infoId = IndexerMode.CreateGuid();
        Guid addrId = IndexerMode.CreateGuid();
        Guid loginId = IndexerMode.CreateGuid();
        Guid groupId = IndexerMode.CreateGuid();
        Guid versionIdOld = IndexerMode.CreateGuid();
        Guid versionIdNew = IndexerMode.CreateGuid();

        string username = $"parity_u_{tag}";
        string email = $"parity_{tag}@npon.vn";
        string phone = $"09{Math.Abs(tag.GetHashCode()) % 100000000:D8}";
        string initialPwd = "hashed_pwd_v1";
        string updatedPwd = "hashed_pwd_v2";
        string sessionId = $"sess_{tag}";
        string refreshToken = $"rtok_{tag}";
        string hostCode = $"host_{tag}";
        string ctrlCodeKeep = $"ctrl_keep_{tag}";
        string ctrlCodeOld = $"ctrl_old_{tag}";
        string ctrlCodeOrphan = $"ctrl_orphan_{tag}";
        DateTime nowUtc = DateTime.UtcNow;

        bool isArrayParamEngine = engine is EDb.Postgres or EDb.YugaBytePg or EDb.MongoDb or EDb.Neo4J or EDb.Redis or EDb.ElasticSearch;
        bool isCqlListEngine = engine is EDb.Cassandra or EDb.ScyllaDb;

        object FormatIdList(params Guid[] ids) =>
            isArrayParamEngine ? ids :
            isCqlListEngine ? ids.ToList() :
            string.Join(',', ids);

        object FormatStrList(params string[] vals) =>
            isArrayParamEngine ? vals :
            isCqlListEngine ? vals.ToList() :
            string.Join(',', vals);

        // 1. account_insert (account 1 & account 2)
        await MustExecuteAsync(executor, factory, "account_insert", cmd =>
        {
            SetParam(cmd, "id", accountId);
            SetParam(cmd, "username", username);
            SetParam(cmd, "password", initialPwd);
            SetParam(cmd, "full_name", "Parity User One");
            SetParam(cmd, "phone_number", phone);
            SetParam(cmd, "avatar_url", "https://cdn.npon.vn/a1.png");
            SetParam(cmd, "permission", (int)EPermission.Administrator);
            SetParam(cmd, "email", email);
            SetParam(cmd, "status", (int)EAccountStatus.Active);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        await MustExecuteAsync(executor, factory, "account_insert", cmd =>
        {
            SetParam(cmd, "id", accountId2);
            SetParam(cmd, "username", $"parity_u2_{tag}");
            SetParam(cmd, "password", initialPwd);
            SetParam(cmd, "full_name", "Parity User Two");
            SetParam(cmd, "phone_number", $"08{Math.Abs(tag.GetHashCode()) % 100000000:D8}");
            SetParam(cmd, "avatar_url", "https://cdn.npon.vn/a2.png");
            SetParam(cmd, "permission", (int)EPermission.User);
            SetParam(cmd, "email", $"parity2_{tag}@npon.vn");
            SetParam(cmd, "status", (int)EAccountStatus.Active);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 2. account_get_by_id
        var accById = await MustQueryFirstAsync<AccountRModel>(executor, factory, "account_get_by_id",
            cmd => SetParam(cmd, "id", accountId));
        Assert.NotNull(accById);
        Assert.Equal(accountId, accById!.Id);
        Assert.Equal(username, accById.UserName);
        Assert.Equal(email, accById.Email);

        // 3. account_get_by_ids
        var accByIds = await MustQueryListAsync<AccountRModel>(executor, factory, "account_get_by_ids",
            cmd => SetParam(cmd, "ids", FormatIdList(accountId, accountId2)));
        Assert.True(accByIds.Count >= 1, $"[{engine}] account_get_by_ids returned 0 rows.");

        // 4. account_get_by_username_or_phone_number_or_email
        var accByAny = await MustQueryListAsync<AccountRModel>(executor, factory, "account_get_by_username_or_phone_number_or_email", cmd =>
        {
            SetParam(cmd, "username", username);
            SetParam(cmd, "phone_number", phone);
            SetParam(cmd, "email", email);
        });
        Assert.Contains(accByAny, a => a.Id == accountId);

        // 5. account_get_by_username_and_password
        var accByAuth = await MustQueryFirstAsync<AccountRModel>(executor, factory, "account_get_by_username_and_password", cmd =>
        {
            SetParam(cmd, "username", username);
            SetParam(cmd, "password", initialPwd);
        });
        Assert.NotNull(accByAuth);
        Assert.Equal(accountId, accByAuth!.Id);

        // 6. account_update_status
        await MustExecuteAsync(executor, factory, "account_update_status", cmd =>
        {
            SetParam(cmd, "id", accountId);
            SetParam(cmd, "status", (int)EAccountStatus.Unactive);
            SetParam(cmd, "updated_at", DateTime.UtcNow);
        });

        // 7. account_update_password
        await MustExecuteAsync(executor, factory, "account_update_password", cmd =>
        {
            SetParam(cmd, "id", accountId);
            SetParam(cmd, "password", updatedPwd);
            SetParam(cmd, "updated_at", DateTime.UtcNow);
        });

        var accAfterUpdate = await MustQueryFirstAsync<AccountRModel>(executor, factory, "account_get_by_id",
            cmd => SetParam(cmd, "id", accountId));
        Assert.NotNull(accAfterUpdate);
        Assert.Equal(updatedPwd, accAfterUpdate!.Password);
        Assert.Equal(EAccountStatus.Unactive, accAfterUpdate.Status);

        // Restore Active status for subsequent permission checks
        await MustExecuteAsync(executor, factory, "account_update_status", cmd =>
        {
            SetParam(cmd, "id", accountId);
            SetParam(cmd, "status", (int)EAccountStatus.Active);
            SetParam(cmd, "updated_at", DateTime.UtcNow);
        });

        // 8. account_search
        var searched = await MustQueryListAsync<AccountRModel>(executor, factory, "account_search", cmd =>
        {
            SetParam(cmd, "keyword", username);
            SetParam(cmd, "permissions", isArrayParamEngine ? new[] { (int)EPermission.Administrator } : (object)"");
            SetParam(cmd, "page_size", 10);
            SetParam(cmd, "page_index", 0);
        });
        Assert.NotNull(searched);

        // 9. account_info_upsert
        await MustExecuteAsync(executor, factory, "account_info_upsert", cmd =>
        {
            SetParam(cmd, "id", infoId);
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "full_name", "Parity Info FullName");
            SetParam(cmd, "date_of_birth", new DateTime(1992, 5, 10, 0, 0, 0, DateTimeKind.Utc));
            SetParam(cmd, "gender", (int)EAccountGender.Male);
            SetParam(cmd, "occupation", "Engineer");
            SetParam(cmd, "marital_status", "Single");
            SetParam(cmd, "bio", "Parity test bio");
            SetParam(cmd, "website", "https://npon.vn");
            SetParam(cmd, "social_links", "{}");
            SetParam(cmd, "identification_number", $"ID{tag}");
            SetParam(cmd, "passport_number", $"PP{tag}");
            SetParam(cmd, "tax_code", $"TX{tag}");
            SetParam(cmd, "company_name", "NpOn");
            SetParam(cmd, "company_address", "HCMC");
            SetParam(cmd, "status", 1);
            SetParam(cmd, "current_lang_code", "VN");
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 10. account_info_active_get_by_id
        var infoById = await MustQueryFirstAsync<AccountInfoRModel>(executor, factory, "account_info_active_get_by_id",
            cmd => SetParam(cmd, "account_id", accountId));
        Assert.NotNull(infoById);
        Assert.Equal(accountId, infoById!.AccountId);
        Assert.Equal("Parity Info FullName", infoById.FullName);

        // 11. account_info_active_get_by_ids
        var infoByIds = await MustQueryListAsync<AccountInfoRModel>(executor, factory, "account_info_active_get_by_ids",
            cmd => SetParam(cmd, "account_ids", FormatIdList(accountId)));
        Assert.NotEmpty(infoByIds);

        // 12. account_address_upsert
        await MustExecuteAsync(executor, factory, "account_address_upsert", cmd =>
        {
            SetParam(cmd, "id", addrId);
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "country_id", Guid.Empty);
            SetParam(cmd, "province_id", Guid.Empty);
            SetParam(cmd, "district_id", Guid.Empty);
            SetParam(cmd, "ward_id", Guid.Empty);
            SetParam(cmd, "address_line", $"123 Parity Street {tag}");
            SetParam(cmd, "address_type", (int)EAddressType.Default);
            SetParam(cmd, "province_code", "79");
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 13. account_addresses_get_by_ids
        var addrByIds = await MustQueryListAsync<AccountAddressRModel>(executor, factory, "account_addresses_get_by_ids",
            cmd => SetParam(cmd, "ids", FormatIdList(addrId)));
        Assert.NotEmpty(addrByIds);
        Assert.Equal(addrId, addrByIds[0].Id);

        // 14. account_addresses_default_get_by_account_ids
        var defaultAddrs = await MustQueryListAsync<AccountAddressRModel>(executor, factory, "account_addresses_default_get_by_account_ids",
            cmd => SetParam(cmd, "account_ids", FormatIdList(accountId)));
        Assert.NotEmpty(defaultAddrs);
        Assert.Equal(EAddressType.Default, defaultAddrs[0].AddressType);

        // 15. account_login_upsert
        await MustExecuteAsync(executor, factory, "account_login_upsert", cmd =>
        {
            SetParam(cmd, "id", loginId);
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "username", username);
            SetParam(cmd, "password", updatedPwd);
            SetParam(cmd, "auth_type", (int)EAuthentication.WebApp);
            SetParam(cmd, "login_type", (int)ELoginType.Default);
            SetParam(cmd, "full_name", "Parity User One");
            SetParam(cmd, "phone_number", phone);
            SetParam(cmd, "device_id", $"dev_{tag}");
            SetParam(cmd, "token", $"jwt_{tag}");
            SetParam(cmd, "refresh_token", refreshToken);
            SetParam(cmd, "permission", (int)EPermission.Administrator);
            SetParam(cmd, "session_id", sessionId);
            SetParam(cmd, "minute_expire", 60);
            SetParam(cmd, "token_status", (int)ETokenStatus.Active);
            SetParam(cmd, "avatar_url", "https://cdn.npon.vn/a1.png");
            SetParam(cmd, "email", email);
            SetParam(cmd, "refresh_token_date", nowUtc.AddDays(7));
            SetParam(cmd, "last_sync_date", nowUtc);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 16. account_login_info_get_by_session_id
        var loginBySess = await MustQueryFirstAsync<AccountLoginRModel>(executor, factory, "account_login_info_get_by_session_id",
            cmd => SetParam(cmd, "session_id", sessionId));
        Assert.NotNull(loginBySess);
        Assert.Equal(sessionId, loginBySess!.SessionId);
        Assert.Equal(accountId, loginBySess.AccountId);

        // 17. account_login_info_get_by_refresh_token
        var loginByRt = await MustQueryListAsync<AccountLoginRModel>(executor, factory, "account_login_info_get_by_refresh_token",
            cmd => SetParam(cmd, "refresh_token", refreshToken));
        Assert.NotEmpty(loginByRt);

        // 18. account_login_logout_by_session_id
        await MustExecuteAsync(executor, factory, "account_login_logout_by_session_id", cmd =>
        {
            SetParam(cmd, "session_id", sessionId);
            SetParam(cmd, "updated_at", DateTime.UtcNow);
        });

        // 19. account_login_hist_insert
        await MustExecuteAsync(executor, factory, "account_login_hist_insert", cmd =>
        {
            SetParam(cmd, "id", loginId);
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "username", username);
            SetParam(cmd, "password", updatedPwd);
            SetParam(cmd, "auth_type", (int)EAuthentication.WebApp);
            SetParam(cmd, "login_type", (int)ELoginType.Default);
            SetParam(cmd, "full_name", "Parity User One");
            SetParam(cmd, "phone_number", phone);
            SetParam(cmd, "device_id", $"dev_{tag}");
            SetParam(cmd, "token", $"jwt_{tag}");
            SetParam(cmd, "refresh_token", refreshToken);
            SetParam(cmd, "permission", (int)EPermission.Administrator);
            SetParam(cmd, "session_id", sessionId);
            SetParam(cmd, "minute_expire", 60);
            SetParam(cmd, "token_status", (int)ETokenStatus.Inactive);
            SetParam(cmd, "avatar_url", "https://cdn.npon.vn/a1.png");
            SetParam(cmd, "email", email);
            SetParam(cmd, "refresh_token_date", nowUtc.AddDays(7));
            SetParam(cmd, "last_sync_date", nowUtc);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", DateTime.UtcNow);
        });

        // 20. account_group_upsert
        await MustExecuteAsync(executor, factory, "account_group_upsert", cmd =>
        {
            SetParam(cmd, "id", groupId);
            SetParam(cmd, "acc_srv_account_leader_id", accountId);
            SetParam(cmd, "acc_srv_account_member", accountId2);
            SetParam(cmd, "group_name", $"Parity Group {tag}");
            SetParam(cmd, "group_type", (int)EAccountGroupType.PermissionGroup);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 21. account_group_get_by_group_ids
        var groups = await MustQueryListAsync<AccountGroupRModel>(executor, factory, "account_group_get_by_group_ids", cmd =>
        {
            SetParam(cmd, "group_ids", FormatIdList(groupId));
            SetParam(cmd, "page_size", 10);
            SetParam(cmd, "page_index", 0);
        });
        Assert.NotEmpty(groups);
        Assert.Equal(groupId, groups[0].GroupId);

        // 22. account_group_delete_member
        await MustExecuteAsync(executor, factory, "account_group_delete_member", cmd =>
        {
            SetParam(cmd, "id", groupId);
            SetParam(cmd, "acc_srv_account_leader_id", accountId);
            SetParam(cmd, "acc_srv_account_member", accountId2);
        });

        // 23. account_permission_controller_upsert (old version + new version)
        await MustExecuteAsync(executor, factory, "account_permission_controller_upsert", cmd =>
        {
            SetParam(cmd, "host_code", hostCode);
            SetParam(cmd, "version_id", versionIdOld);
            SetParam(cmd, "code", ctrlCodeOld);
            SetParam(cmd, "permission", (int)EPermission.Administrator);
            SetParam(cmd, "description", "Old controller");
            SetParam(cmd, "required_permission", 0);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        await MustExecuteAsync(executor, factory, "account_permission_controller_upsert", cmd =>
        {
            SetParam(cmd, "host_code", hostCode);
            SetParam(cmd, "version_id", versionIdNew);
            SetParam(cmd, "code", ctrlCodeKeep);
            SetParam(cmd, "permission", (int)EPermission.Administrator);
            SetParam(cmd, "description", "Current controller");
            SetParam(cmd, "required_permission", 0);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 24. account_permission_controller_get_by_codes
        var ctrls = await MustQueryListAsync<AccountPermissionControllerRModel>(executor, factory, "account_permission_controller_get_by_codes",
            cmd => SetParam(cmd, "codes", FormatStrList(ctrlCodeKeep)));
        Assert.NotEmpty(ctrls);
        Assert.Equal(ctrlCodeKeep, ctrls[0].Code);

        // 25. account_exception_controller_delete_old_version_by_host_code
        await MustExecuteAsync(executor, factory, "account_exception_controller_delete_old_version_by_host_code", cmd =>
        {
            SetParam(cmd, "host_code", hostCode);
            SetParam(cmd, "version_id", versionIdNew);
        });

        // 26. account_permission_exception_upsert (valid + orphaned)
        await MustExecuteAsync(executor, factory, "account_permission_exception_upsert", cmd =>
        {
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "acc_srv_account_permission_controller_code", ctrlCodeKeep);
            SetParam(cmd, "access_permission", (int)EPermissionAccessController.Enable);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        await MustExecuteAsync(executor, factory, "account_permission_exception_upsert", cmd =>
        {
            SetParam(cmd, "acc_srv_account_id", accountId);
            SetParam(cmd, "acc_srv_account_permission_controller_code", ctrlCodeOrphan);
            SetParam(cmd, "access_permission", (int)EPermissionAccessController.Disable);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // 27. account_exception_controller_get_by_account_id
        var exByAcc = await MustQueryListAsync<AccountPermissionExceptionRModel>(executor, factory, "account_exception_controller_get_by_account_id",
            cmd => SetParam(cmd, "account_id", accountId));
        Assert.Contains(exByAcc, x => x.ControllerCode == ctrlCodeKeep);

        // 28. account_exception_controller_get_by_account_id_and_controller_codes
        var exByAccAndCodes = await MustQueryListAsync<AccountPermissionExceptionRModel>(executor, factory, "account_exception_controller_get_by_account_id_and_controller_codes", cmd =>
        {
            SetParam(cmd, "account_id", accountId);
            SetParam(cmd, "controller_codes", FormatStrList(ctrlCodeKeep));
        });
        Assert.NotEmpty(exByAccAndCodes);

        // 29. account_group_permission_get_list_code_by_group_ids
        var groupPermRes = await executor.ExecuteAsync(factory, "account_group_permission_get_list_code_by_group_ids",
            cmd => SetParam(cmd, "group_ids", FormatIdList(groupId)));
        Assert.True(groupPermRes.Status, $"[{engine}] account_group_permission_get_list_code_by_group_ids failed: {string.Join("; ", groupPermRes.ErrorMessages ?? [])}");

        // 30. account_login_info_to_hist
        await MustExecuteAsync(executor, factory, "account_login_info_to_hist", _ => { });

        // 31. account_permission_exception_delete_orphaned
        await MustExecuteAsync(executor, factory, "account_permission_exception_delete_orphaned", _ => { });

        // 32. account_permission_exception_reconcile
        await MustExecuteAsync(executor, factory, "account_permission_exception_reconcile", cmd =>
        {
            SetParam(cmd, "controller_codes", FormatStrList(ctrlCodeKeep));
            SetParam(cmd, "enable_access", (int)EPermissionAccessController.Enable);
            SetParam(cmd, "disable_access", (int)EPermissionAccessController.Disable);
        });

        sw.Stop();
        output.WriteLine($"[ACCOUNT_PARITY_FUNCTIONAL PASS] Engine={engine} All 32 Account operations executed & verified in {sw.Elapsed.TotalMilliseconds:F1} ms.");
    }

    private static async Task<AccountParityStressMetrics> RunMultiThreadedStressAsync(
        EDb engine,
        IDbFactoryWrapper factory,
        IAccountDbQueryExecutor executor,
        int threads,
        int opsPerThread,
        int warmupOps)
    {
        Guid seedId = IndexerMode.CreateGuid();
        DateTime nowUtc = DateTime.UtcNow;
        await MustExecuteAsync(executor, factory, "account_insert", cmd =>
        {
            SetParam(cmd, "id", seedId);
            SetParam(cmd, "username", $"stress_seed_{seedId:N}");
            SetParam(cmd, "password", "stress_hash");
            SetParam(cmd, "full_name", "Stress Seed");
            SetParam(cmd, "phone_number", "0900000000");
            SetParam(cmd, "avatar_url", "");
            SetParam(cmd, "permission", (int)EPermission.User);
            SetParam(cmd, "email", $"stress_{seedId:N}@npon.vn");
            SetParam(cmd, "status", (int)EAccountStatus.Active);
            SetParam(cmd, "created_at", nowUtc);
            SetParam(cmd, "updated_at", nowUtc);
        });

        // Warmup JIT & IL Emit caches
        for (int i = 0; i < warmupOps; i++)
        {
            var r = await executor.QueryFirstOrDefaultAsync<AccountRModel>(
                factory, "account_get_by_id", cmd => SetParam(cmd, "id", seedId));
            if (!r.Status)
                throw new InvalidOperationException($"[{engine}] Warmup read failed: {string.Join("; ", r.ErrorMessages ?? [])}");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long memBefore = GC.GetTotalMemory(true);
        int g0Before = GC.CollectionCount(0);
        int g1Before = GC.CollectionCount(1);
        int g2Before = GC.CollectionCount(2);

        var latenciesMs = new ConcurrentBag<double>();
        int successCount = 0;
        int errorCount = 0;

        var totalSw = Stopwatch.StartNew();
        Task[] workers = Enumerable.Range(0, threads).Select(workerIdx => Task.Run(async () =>
        {
            Guid workerAccId = IndexerMode.CreateGuid();
            DateTime ts = DateTime.UtcNow;

            for (int iter = 0; iter < opsPerThread; iter++)
            {
                var opSw = Stopwatch.StartNew();
                bool ok;
                try
                {
                    if (iter % 4 == 0)
                    {
                        // Concurrent Write (upsert)
                        var wRes = await executor.ExecuteAsync(factory, "account_insert", cmd =>
                        {
                            SetParam(cmd, "id", workerAccId);
                            SetParam(cmd, "username", $"stress_{workerIdx}_{workerAccId:N}");
                            SetParam(cmd, "password", "stress_hash");
                            SetParam(cmd, "full_name", $"Worker {workerIdx}");
                            SetParam(cmd, "phone_number", $"09{workerIdx:D2}{iter:D6}");
                            SetParam(cmd, "avatar_url", "");
                            SetParam(cmd, "permission", (int)EPermission.User);
                            SetParam(cmd, "email", $"w{workerIdx}_{workerAccId:N}@npon.vn");
                            SetParam(cmd, "status", (int)EAccountStatus.Active);
                            SetParam(cmd, "created_at", ts);
                            SetParam(cmd, "updated_at", DateTime.UtcNow);
                        });
                        ok = wRes.Status;
                    }
                    else
                    {
                        // Concurrent Read + IL Emit mapping
                        var rRes = await executor.QueryFirstOrDefaultAsync<AccountRModel>(
                            factory, "account_get_by_id", cmd => SetParam(cmd, "id", seedId));
                        ok = rRes.Status && rRes.Data != null && rRes.Data.Id == seedId;
                    }
                }
                catch
                {
                    ok = false;
                }

                opSw.Stop();
                latenciesMs.Add(opSw.Elapsed.TotalMilliseconds);
                if (ok) Interlocked.Increment(ref successCount);
                else Interlocked.Increment(ref errorCount);
            }
        })).ToArray();

        await Task.WhenAll(workers);
        totalSw.Stop();

        long memAfter = GC.GetTotalMemory(false);
        int g0Delta = GC.CollectionCount(0) - g0Before;
        int g1Delta = GC.CollectionCount(1) - g1Before;
        int g2Delta = GC.CollectionCount(2) - g2Before;

        double[] sorted = latenciesMs.ToArray();
        Array.Sort(sorted);
        int totalOps = successCount + errorCount;
        double elapsedMs = Math.Max(0.1, totalSw.Elapsed.TotalMilliseconds);
        double opsPerSec = (totalOps / elapsedMs) * 1000.0;

        return new AccountParityStressMetrics(
            Engine: engine,
            Threads: threads,
            TotalOps: totalOps,
            SuccessOps: successCount,
            ErrorOps: errorCount,
            ElapsedMs: elapsedMs,
            ThroughputOpsPerSec: opsPerSec,
            MeanLatencyMs: sorted.Length > 0 ? sorted.Average() : 0,
            P50LatencyMs: Percentile(sorted, 0.50),
            P95LatencyMs: Percentile(sorted, 0.95),
            P99LatencyMs: Percentile(sorted, 0.99),
            MaxLatencyMs: sorted.Length > 0 ? sorted[^1] : 0,
            Gen0Delta: g0Delta,
            Gen1Delta: g1Delta,
            Gen2Delta: g2Delta,
            ManagedMemoryDeltaBytes: memAfter - memBefore);
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        int idx = (int)Math.Ceiling(p * sorted.Length) - 1;
        return sorted[Math.Clamp(idx, 0, sorted.Length - 1)];
    }

    private static async Task MustExecuteAsync(
        IAccountDbQueryExecutor executor,
        IDbFactoryWrapper factory,
        string code,
        Action<NpOnDbExecuteCommand> configure)
    {
        CommonResponse<INpOnWrapperResult?> res = await executor.ExecuteAsync(factory, code, configure);
        Assert.True(res.Status, $"[{factory.GetDbType()}] '{code}' failed: {string.Join("; ", res.ErrorMessages ?? [])}");
    }

    private static async Task<List<T>> MustQueryListAsync<T>(
        IAccountDbQueryExecutor executor,
        IDbFactoryWrapper factory,
        string code,
        Action<NpOnDbExecuteCommand> configure) where T : class
    {
        CommonResponse<List<T>?> res = await executor.QueryListAsync<T>(factory, code, configure);
        Assert.True(res.Status && res.Data != null, $"[{factory.GetDbType()}] '{code}' failed: {string.Join("; ", res.ErrorMessages ?? [])}");
        return res.Data!;
    }

    private static async Task<T?> MustQueryFirstAsync<T>(
        IAccountDbQueryExecutor executor,
        IDbFactoryWrapper factory,
        string code,
        Action<NpOnDbExecuteCommand> configure) where T : class
    {
        CommonResponse<T?> res = await executor.QueryFirstOrDefaultAsync<T>(factory, code, configure);
        Assert.True(res.Status, $"[{factory.GetDbType()}] '{code}' failed: {string.Join("; ", res.ErrorMessages ?? [])}");
        return res.Data;
    }

    private static void SetParam(NpOnDbExecuteCommand cmd, string name, object? value)
    {
        if (cmd.Parameters != null && cmd.Parameters.Any(p => string.Equals(p.ParamName, name, StringComparison.OrdinalIgnoreCase)))
        {
            cmd.AddParameterValue(name, value ?? DBNull.Value);
        }
    }

    #endregion

    #region Live QueryService / FldMasterService Client Seam & Embedded DDL

    private sealed class LiveQueryClientHandle(IQueryCommandClient client, Func<ValueTask> disposeAsync) : IAsyncDisposable
    {
        public IQueryCommandClient Client { get; } = client;
        public ValueTask DisposeAsync() => disposeAsync();
    }

    private sealed class InProcessFldMasterQueryClient(
        FldMasterService service,
        IQueryCommandCache l1Cache) : IQueryCommandClient
    {
        public async Task<NpOnDbExecuteCommand?> GetExecCommandAsync(
            string code,
            EDb dbType,
            CancellationToken cancellationToken = default)
        {
            var r = await GetExecCommandResultAsync(code, dbType, cancellationToken);
            return r.Status ? r.Data : null;
        }

        public async Task<CommonResponse<NpOnDbExecuteCommand?>> GetExecCommandResultAsync(
            string code,
            EDb dbType,
            CancellationToken cancellationToken = default)
        {
            var response = new CommonResponse<NpOnDbExecuteCommand?>();
            if (string.IsNullOrWhiteSpace(code))
            {
                response.SetFail("Query code must be specified.", EErrorCode.NullRequestExceptions);
                return response;
            }

            if (dbType == EDb.Unknown || !dbType.IsValid())
            {
                response.SetFail($"DbType (EDb) must be valid and cannot be Unknown (0) for query '{code}'.",
                    EErrorCode.NullRequestExceptions);
                return response;
            }

            if (l1Cache.TryGet(code, dbType, out var cached) && cached != null)
            {
                response.Data = QueryProtoCommandClient.CloneExecuteCommand(cached);
                response.SetSuccess();
                return response;
            }

            CommonResponse<MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels.CommandRModel?> serviceResp =
                await service.GetExecCommand(new QueryContractExecutionCommand(code, dbType));

            if (!serviceResp.Status || serviceResp.Data == null)
            {
                response.SetFail(serviceResp.ErrorMessages, serviceResp.ErrorCode ?? EErrorCode.NotFound);
                return response;
            }

            l1Cache.AddOrUpdate(code, dbType, serviceResp.Data);
            response.Data = QueryProtoCommandClient.CloneExecuteCommand(serviceResp.Data);
            response.SetSuccess();
            return response;
        }

        public Task<int> RefreshCodesAsync(
            QuerySyncItem[]? items,
            string[]? legacyCodes = null,
            bool isFullReload = false,
            CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class InterServiceJwtInterceptor(string token, string serviceName) : Interceptor
    {
        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
            TRequest request,
            ClientInterceptorContext<TRequest, TResponse> context,
            AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
        {
            var headers = new Metadata();
            if (context.Options.Headers != null)
            {
                foreach (var entry in context.Options.Headers)
                    headers.Add(entry);
            }
            headers.Add(DefaultHeaderConstant.GrpcInterServiceAuthToken, token);
            headers.Add(DefaultHeaderConstant.GrpcInterServiceServiceName, serviceName);
            var nextContext = new ClientInterceptorContext<TRequest, TResponse>(
                context.Method, context.Host, context.Options.WithHeaders(headers));
            return continuation(request, nextContext);
        }
    }

    private static async Task<LiveQueryClientHandle> CreateLiveQueryClientAsync()
    {
        string? explicitUrl = Environment.GetEnvironmentVariable("NPON_QUERY_URL");
        if (!string.IsNullOrWhiteSpace(explicitUrl))
        {
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
            var channel = GrpcChannel.ForAddress(explicitUrl.Trim());
            string secret = GetEnv("NPON_INTERSERVICE_SECRET", "NpOn-InterService-Secret-Key-2024-Change-In-Production");
            var tokenSvc = new InterServiceTokenService(secret, TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(360));
            string jwt = tokenSvc.GenerateToken(EInterServiceIdentity.AccountService.GetDisplayName());
            CallInvoker invoker = channel.Intercept(new InterServiceJwtInterceptor(jwt, EInterServiceIdentity.AccountService.GetDisplayName()));
            IFldMasterService grpcClient = invoker.CreateGrpcService<IFldMasterService>();
            var client = new QueryProtoCommandClient(grpcClient, new QueryCommandL1Cache());
            return new LiveQueryClientHandle(client, async () => await channel.ShutdownAsync());
        }

        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IsUseCachingExecutionQueryService"] = "true"
            })
            .Build()
            .InitConfigs(typeof(EApplicationConfiguration));

        string generalPgConn = GetEnv(
            "NPON_GENERAL_PG_CONN",
            "Host=127.0.0.1;Port=5432;Username=postgres;Password=password;Database=general;Maximum Pool Size=32;Timeout=5;");

        var pg = new PostgresFactoryWrapper(generalPgConn, connectionNumber: 4, isUseCaching: false);
        var cache = new WrapperCacheStore<string, List<QueryContractTblFldRModel>>();
        var svc = new FldMasterService(cache, pg, NullLogger<CommonService>.Instance);
        var inProcClient = new InProcessFldMasterQueryClient(svc, new QueryCommandL1Cache());
        return new LiveQueryClientHandle(inProcClient, () => pg.DisposeAsync());
    }

    private static async Task EnsureSqliteOrDuckDbSchemaAsync(IDbFactoryWrapper factory, bool isDuckDb)
    {
        string[] statements =
        [
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account (
                id VARCHAR(64) PRIMARY KEY,
                username VARCHAR(255) NOT NULL,
                password VARCHAR(255) NOT NULL,
                full_name VARCHAR(500),
                phone_number VARCHAR(20),
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                avatar_url TEXT,
                permission INTEGER DEFAULT 0,
                email VARCHAR(200),
                status INTEGER DEFAULT 0
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_info (
                id VARCHAR(64) PRIMARY KEY,
                acc_srv_account_id VARCHAR(64) NOT NULL,
                full_name VARCHAR(200),
                date_of_birth TIMESTAMP,
                gender INTEGER,
                occupation VARCHAR(200),
                marital_status VARCHAR(50),
                bio TEXT,
                website VARCHAR(200),
                social_links TEXT,
                identification_number VARCHAR(50),
                passport_number VARCHAR(50),
                tax_code VARCHAR(50),
                company_name VARCHAR(200),
                company_address TEXT,
                status INTEGER DEFAULT 0,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                current_lang_code VARCHAR(10)
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_address (
                id VARCHAR(64) PRIMARY KEY,
                acc_srv_account_id VARCHAR(64) NOT NULL,
                country_id VARCHAR(64),
                province_id VARCHAR(64),
                district_id VARCHAR(64),
                ward_id VARCHAR(64),
                address_line VARCHAR(500),
                address_type INTEGER DEFAULT 0,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                province_code VARCHAR(50)
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_group (
                id VARCHAR(64) NOT NULL,
                acc_srv_account_leader_id VARCHAR(64) NOT NULL,
                acc_srv_account_member VARCHAR(64) NOT NULL,
                group_name VARCHAR(500),
                group_type INTEGER DEFAULT 0,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (id, acc_srv_account_leader_id, acc_srv_account_member)
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_group_permission_controller (
                acc_srv_account_group_id VARCHAR(64) NOT NULL,
                acc_srv_account_permission_controller_code VARCHAR(200) NOT NULL,
                access_permission INTEGER NOT NULL,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (acc_srv_account_group_id, acc_srv_account_permission_controller_code)
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_login (
                id VARCHAR(64) PRIMARY KEY,
                acc_srv_account_id VARCHAR(64) NOT NULL,
                username VARCHAR(255) NOT NULL,
                password VARCHAR(255) NOT NULL,
                auth_type INTEGER NOT NULL,
                login_type INTEGER NOT NULL,
                full_name VARCHAR(500),
                phone_number VARCHAR(20),
                device_id VARCHAR(200),
                token TEXT,
                refresh_token TEXT,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                permission INTEGER DEFAULT 0,
                session_id VARCHAR(200),
                minute_expire INTEGER DEFAULT 0,
                token_status INTEGER DEFAULT 0,
                avatar_url TEXT,
                email VARCHAR(200),
                refresh_token_date TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                last_sync_date TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_login_hist (
                id VARCHAR(64),
                acc_srv_account_id VARCHAR(64),
                username VARCHAR(255),
                password VARCHAR(255),
                auth_type INTEGER,
                login_type INTEGER,
                full_name VARCHAR(500),
                phone_number VARCHAR(20),
                device_id VARCHAR(200),
                token TEXT,
                refresh_token TEXT,
                created_at TIMESTAMP,
                updated_at TIMESTAMP,
                permission INTEGER,
                session_id VARCHAR(200),
                minute_expire INTEGER,
                token_status INTEGER,
                avatar_url TEXT,
                email VARCHAR(200),
                refresh_token_date TIMESTAMP,
                last_sync_date TIMESTAMP
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_permission_controller (
                host_code VARCHAR(200) NOT NULL,
                version_id VARCHAR(64) NOT NULL,
                code VARCHAR(200) NOT NULL,
                permission INTEGER DEFAULT 0,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                description VARCHAR(255),
                required_permission INTEGER,
                PRIMARY KEY (host_code, code)
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS acc_srv_account_permission_exception (
                acc_srv_account_id VARCHAR(64) NOT NULL,
                acc_srv_account_permission_controller_code VARCHAR(200) NOT NULL,
                access_permission INTEGER NOT NULL,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                updated_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (acc_srv_account_id, acc_srv_account_permission_controller_code)
            );
            """
        ];

        foreach (string ddl in statements)
        {
            INpOnWrapperResult? res = await factory.ExecuteAsync(ddl, []);
            Assert.True(res is { Status: true }, $"Failed creating {(isDuckDb ? "DuckDB" : "SQLite")} schema: {res?.ErrorMessage}");
        }
    }

    private static string GetEnv(string key, string fallback)
    {
        string? val = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(val) ? fallback : val.Trim();
    }

    private static int GetEnvInt(string key, int fallback)
    {
        string? val = Environment.GetEnvironmentVariable(key);
        return int.TryParse(val, out int parsed) && parsed > 0 ? parsed : fallback;
    }

    #endregion
}
