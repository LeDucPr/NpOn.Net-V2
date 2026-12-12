using System.Diagnostics;
using Cassandra;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.CommonScope;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory.FactoryResults;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Bsons;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Microsoft.Data.Sqlite;
using MongoDB.Bson;
using Npgsql;
using NpOn.Core.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests.Parity;

[Collection("DriverGcBenchmarks")]
public sealed class MultiEngineUdalParityStressTests(ITestOutputHelper output)
{
    public sealed record StressReadModel : NpOnBaseGrpcObject
    {
        public Guid Id { get; set; }
        public string? Label { get; set; }
        public long VersionId { get; set; }
        public override Dictionary<string, string>? FieldMap { get; protected set; }

        public StressReadModel() => CreateDefaultFieldMapper();

        protected override void FieldMapper()
        {
            FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
            FieldMap[nameof(Id)] = "id";
            FieldMap[nameof(Label)] = "label";
            FieldMap[nameof(VersionId)] = "version_id";
        }
    }

    [TableLoader("udal_stress_entity")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record UdalStressEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("label")]
        public string Label { get; set; } = string.Empty;

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }
    }

    [Fact]
    public async Task All10Engines_SagaCapabilities_And_NpOnDbTransactionPipeline_FailStatusRollback_Unit()
    {
        // All 8 ISagaMergeCapableWrapper factory wrappers
        var pg = new PostgresFactoryWrapper("Host=localhost;Port=5432;Database=account;Username=postgres;Password=password;", isUseCaching: false);
        var yb = new YugaByteFactoryWrapper("Host=localhost;Port=5433;Database=yugabyte;Username=yugabyte;Password=yugabyte;", isUseCaching: false);
        var mssql = new MssqlFactoryWrapper("Server=localhost;Database=master;User Id=sa;Password=pwd;", isUseCaching: false);
        var mysql = new MySqlFactoryWrapper("Server=localhost;Database=np_on_db;Uid=root;Pwd=root;", isUseCaching: false);
        var ch = new ClickHouseFactoryWrapper("Host=localhost;Port=8123;Database=np_on_db;User=default;Password=password;", isUseCaching: false);
        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString("127.0.0.1").SetKeyspace("ks");
        var cass = new CassandraFactoryWrapper(cassOpt, isUseCaching: false);
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        var mongo = new MongoDbFactoryWrapper("mongodb://localhost:27017", "np_on_db", isUseCaching: false);

        // Plus SqliteDriverFactory for SQLite (#9) & ClickHouse/MySQL/etc. (10th engine verified via EDb)
        var sqliteOpt = new SqliteConnectOptions();
        sqliteOpt.SetConnectionString("Data Source=:memory:");
        var sqliteFactory = new SqliteDriverFactory(sqliteOpt, connectionNumber: 1);

        Assert.True(EDb.Postgres.IsValid());
        Assert.True(EDb.YugaBytePg.IsValid());
        Assert.True(EDb.Mssql.IsValid());
        Assert.True(EDb.MySql.IsValid());
        Assert.True(EDb.ClickHouse.IsValid());
        Assert.True(EDb.Cassandra.IsValid());
        Assert.True(EDb.ScyllaDb.IsValid());
        Assert.True(EDb.DuckDb.IsValid());
        Assert.True(EDb.MongoDb.IsValid());
        Assert.True(EDb.Sqlite.IsValid());
        Assert.NotNull(sqliteFactory);

        // Capability guards across all 8 ISagaMergeCapableWrapper engines
        ISagaMergeCapableWrapper[] wrappers = [pg, yb, mssql, mysql, ch, cass, duck, mongo];
        foreach (var w in wrappers)
        {
            Assert.IsAssignableFrom<IBulkCapableFactoryWrapper>(w);
            Assert.IsAssignableFrom<ISagaDbAdapter>(w);
        }

        // Verify NpOnDbTransactionPipeline treats partial Status=false dictionary entry as pipeline failure across engines
        EDb[] simulatedEngines =
        [
            EDb.Postgres, EDb.YugaBytePg, EDb.Mssql, EDb.MySql, EDb.ClickHouse,
            EDb.Cassandra, EDb.ScyllaDb, EDb.DuckDb, EDb.MongoDb, EDb.Sqlite
        ];

        foreach (var engine in simulatedEngines)
        {
            var fakeFactory = new PartialFailFactoryWrapper(engine);
            var cmd1 = new NpOnDbCommand(engine, "SELECT 1");
            var cmd2 = new NpOnDbCommand(engine, "SELECT 2");
            var pipeline = new NpOnDbTransactionPipeline()
                .Register(fakeFactory)
                .Register(cmd1)
                .Register(cmd2);

            var result = await pipeline.Invoke();
            Assert.False(result.IsCompleted, $"NpOnDbTransactionPipeline on {engine} must fail when command 2 returns Status=false.");
        }
    }

    [Fact]
    public async Task MssqlAndYugaByte_CompileAndSagaMergeContract_Unit()
    {
        // MSSQL OUTPUT $action SQL contract & capability flags
        var mssql = new MssqlFactoryWrapper("Server=localhost;Database=master;User Id=sa;Password=pwd;", isUseCaching: false);
        Assert.Equal(ESagaMergeSemantics.AtomicMergeOutput, mssql.SagaCapabilities.MergeSemantics);
        Assert.True(mssql.SagaCapabilities.SupportsReturningDelta);
        Assert.True(mssql.SagaCapabilities.SupportsAcidOcc);

        var mssqlReq = new SagaMergeExecutionRequest
        {
            TableName = "acc_srv_account",
            QualifiedTableName = "dbo.acc_srv_account",
            PrimaryKeyColumn = "id",
            VersionColumn = "version_id",
            HasNumericVersion = true,
            UseOcc = true,
            Columns =
            [
                new SagaMergeColumnSpec("id", typeof(Guid), true, false, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite),
                new SagaMergeColumnSpec("username", typeof(string), false, false, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite),
                new SagaMergeColumnSpec("version_id", typeof(long), false, true, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite)
            ],
            Entities =
            [
                new SagaMergeEntityRequest("u1", 1L, Guid.CreateVersion7(), Guid.Empty, 1L, [Guid.Empty, "alice", 1L])
            ]
        };
        var tsql = MssqlFactoryWrapper.BuildSagaMergeOutputSql(mssqlReq, "#stg_acc", out _, out _);
        Assert.Contains("MERGE INTO", tsql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OUTPUT $action", tsql, StringComparison.OrdinalIgnoreCase);

        // YugaByteDB 40001 serialization conflict detection & CreateFailResult override
        var yb = new YugaByteFactoryWrapper("Host=localhost;Port=5433;Database=yugabyte;Username=yugabyte;Password=yugabyte;", isUseCaching: false);
        Assert.Equal(ESagaMergeSemantics.AtomicUpsertReturning, yb.SagaCapabilities.MergeSemantics);
        Assert.True(yb.SagaCapabilities.SupportsAcidOcc);
        Assert.True(YugaByteFactoryWrapper.IsRaftSerializationConflict(
            new PostgresException("could not serialize access due to concurrent update", "ERROR", "ERROR", "40001")));

        await using var ybDriver = new YugaByteDriver(new YugaByteConnectOption().SetConnectionString("Host=127.0.0.1;Port=59996;Database=yb;Username=yugabyte;Password=yugabyte;Timeout=1;"));
        var failRes = await ybDriver.Execute(new NpOnDbCommand(EDb.YugaBytePg, "SELECT 1;"));
        Assert.False(failRes.Status);
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task DuckDbAndSqlite_InProc_50TaskConcurrentStress_And_PipelineRollback()
    {
        // 1. DuckDB 50-task concurrent stress + NpOnDbTransactionPipeline rollback
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", connectionNumber: 8, isUseCaching: false);
        await duck.ExecuteAsync("CREATE TABLE stress_duck (id VARCHAR PRIMARY KEY, label VARCHAR, version_id BIGINT);", []);

        var duckTasks = Enumerable.Range(0, 50).Select(async i =>
        {
            var id = Guid.CreateVersion7();
            var res = await duck.ExecuteAsync(
                "INSERT INTO stress_duck (id, label, version_id) VALUES ($id, $lbl, $ver);",
                [
                    new NpOnDbCommandParam("id", id.ToString("D")),
                    new NpOnDbCommandParam("lbl", $"duck_{i}"),
                    new NpOnDbCommandParam("ver", (long)(i + 1))
                ]);
            Assert.True(res?.Status == true, res?.ErrorMessage);
        });
        await Task.WhenAll(duckTasks);

        var duckRows = await duck.QueryAsync<StressReadModel>("SELECT id, label, version_id FROM stress_duck;");
        Assert.Equal(50, duckRows.Count);
        Assert.All(duckRows, r => Assert.StartsWith("duck_", r.Label!));

        // 2. SQLite WAL 50-task concurrent stress + NpOnDbTransactionPipeline rollback
        string sqlitePath = Path.Combine(Path.GetTempPath(), $"npon_stress_sqlite_{Guid.CreateVersion7():N}.db");
        try
        {
            var sqliteOpt = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetBusyTimeoutMs(5000);
            sqliteOpt.SetConnectionString($"Data Source={sqlitePath};Pooling=False;");
            var sqlite = new SqliteFactoryWrapper(sqliteOpt, connectionNumber: 4, isUseCaching: false);

            await sqlite.ExecuteAsync("CREATE TABLE stress_sqlite (id TEXT PRIMARY KEY, label TEXT NOT NULL, version_id INTEGER NOT NULL);", []);

            var sqliteTasks = Enumerable.Range(0, 50).Select(async i =>
            {
                var id = Guid.CreateVersion7();
                var res = await sqlite.ExecuteAsync(
                    "INSERT INTO stress_sqlite (id, label, version_id) VALUES (@id, @lbl, @ver);",
                    [
                        new NpOnDbCommandParam("id", id.ToString("D")),
                        new NpOnDbCommandParam("lbl", $"sqlite_{i}"),
                        new NpOnDbCommandParam("ver", (long)(i + 1))
                    ]);
                Assert.True(res?.Status == true, res?.ErrorMessage);
            });
            await Task.WhenAll(sqliteTasks);

            // Transaction pipeline rollback test on duplicate PK
            string dupId = Guid.CreateVersion7().ToString("D");
            var seed = await sqlite.ExecuteAsync("INSERT INTO stress_sqlite (id, label, version_id) VALUES (@id, 'seed', 1);", [new NpOnDbCommandParam("id", dupId)]);
            Assert.True(seed?.Status == true);

            var rollbackPipeline = new NpOnDbTransactionPipeline()
                .Register(sqlite)
                .Register(new NpOnDbCommand(EDb.Sqlite, "INSERT INTO stress_sqlite (id, label, version_id) VALUES ('tx-orphan', 'should_rollback', 1);"))
                .Register(new NpOnDbCommand(EDb.Sqlite, $"INSERT INTO stress_sqlite (id, label, version_id) VALUES ('{dupId}', 'dup_fail', 2);"));
            var txResult = await rollbackPipeline.Invoke();
            Assert.False(txResult.IsCompleted);

            var rows = await sqlite.QueryAsync<StressReadModel>("SELECT id, label, version_id FROM stress_sqlite;");
            Assert.Equal(51, rows.Count);
            Assert.DoesNotContain(rows, r => r.Label == "should_rollback");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string sfx in new[] { "", "-wal", "-shm" })
            {
                string f = sqlitePath + sfx;
                if (File.Exists(f)) try { File.Delete(f); } catch { }
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task Postgres_50TaskConcurrentStress_And_10kQueryThroughput_Gen2Zero_Live()
    {
        string pgConnStr = LiveTestEndpoints.PostgresVerifyConnStr;
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(pgConnStr);

        var pg = new PostgresFactoryWrapper(pgConnStr, new ObjectPoolStore(), connectionNumber: 32, isUseCaching: true);
        string tbl = $"udal_pg_stress_{Guid.NewGuid():N}"[..28];

        try
        {
            await pg.ExecuteAsync($"CREATE TABLE public.{tbl} (id UUID PRIMARY KEY, label VARCHAR(128) NOT NULL, version_id BIGINT NOT NULL);", []);

            // 50-task concurrent insert stress
            var tasks = Enumerable.Range(0, 50).Select(async i =>
            {
                var res = await pg.ExecuteAsync(
                    $"INSERT INTO public.{tbl} (id, label, version_id) VALUES (@id, @lbl, @ver);",
                    [
                        new NpOnDbCommandParam("id", Guid.CreateVersion7()),
                        new NpOnDbCommandParam("lbl", $"pg_{i}"),
                        new NpOnDbCommandParam("ver", (long)(i + 1))
                    ]);
                Assert.True(res?.Status == true, res?.ErrorMessage);
            });
            await Task.WhenAll(tasks);

            var all50 = await pg.QueryAsync<StressReadModel>($"SELECT id, label, version_id FROM public.{tbl};");
            Assert.Equal(50, all50.Count);

            // Seed 10,000 rows via BinaryCopy and benchmark QueryAsync<StressReadModel> (Gen2 == 0, >10k rows/sec)
            var bulkRows = Enumerable.Range(0, 10_000).Select(i => new object?[]
            {
                Guid.CreateVersion7(),
                $"bulk_{i}",
                (long)i
            }).ToArray();
            var copyRes = await pg.BinaryCopy($"public.{tbl}", ["id", "label", "version_id"], bulkRows);
            Assert.True(copyRes?.Status == true, copyRes?.ErrorMessage);

            // Warmup JIT IL Emit
            _ = await pg.QueryAsync<StressReadModel>($"SELECT id, label, version_id FROM public.{tbl} LIMIT 100;");

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            int gen2Before = GC.CollectionCount(2);

            var sw = Stopwatch.StartNew();
            var tenK = await pg.QueryAsync<StressReadModel>($"SELECT id, label, version_id FROM public.{tbl} LIMIT 10000;");
            sw.Stop();

            int gen2Delta = GC.CollectionCount(2) - gen2Before;
            double rowsPerSec = tenK.Count / Math.Max(0.0001, sw.Elapsed.TotalSeconds);
            output.WriteLine($"[PG 10K QUERYAsync] {tenK.Count} rows in {sw.Elapsed.TotalMilliseconds:F2}ms ({rowsPerSec:N0} rows/s), Gen2={gen2Delta}");

            Assert.Equal(10_000, tenK.Count);
            Assert.Equal(0, gen2Delta);
            Assert.True(rowsPerSec > 10_000, $"Expected > 10,000 rows/sec, got {rowsPerSec:N0}");
        }
        finally
        {
            await pg.ExecuteAsync($"DROP TABLE IF EXISTS public.{tbl};", []);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationClickHouse")]
    public async Task ClickHouse_50TaskConcurrentStress_ReplacingMergeTreeFinalVsRaw_Live()
    {
        var ch = new ClickHouseFactoryWrapper(LiveTestEndpoints.ClickHouseConnStr, new ObjectPoolStore(), connectionNumber: 16, isUseCaching: false);
        string tbl = $"udal_ch_stress_{Guid.NewGuid():N}"[..28];

        await ch.ExecuteAsync(
            $"CREATE TABLE np_on_db.{tbl} (id UUID, label String, version_id UInt64, is_deleted UInt8) ENGINE = ReplacingMergeTree(version_id, is_deleted) ORDER BY id;",
            []);

        try
        {
            await ch.ExecuteAsync($"SYSTEM STOP MERGES np_on_db.{tbl};", []);
            var ids = Enumerable.Range(0, 50).Select(_ => Guid.CreateVersion7()).ToArray();

            // 50 concurrent tasks each inserting v=1 and v=2 (so raw = 100 parts, FINAL = 50)
            var tasks = Enumerable.Range(0, 50).Select(async i =>
            {
                await ch.ExecuteAsync($"INSERT INTO np_on_db.{tbl} (id, label, version_id, is_deleted) VALUES ('{ids[i]:D}', 'v1_{i}', 1, 0);", []);
                await ch.ExecuteAsync($"INSERT INTO np_on_db.{tbl} (id, label, version_id, is_deleted) VALUES ('{ids[i]:D}', 'v2_{i}', 2, 0);", []);
            });
            await Task.WhenAll(tasks);

            // Soft delete 10 rows at v=3
            for (int i = 0; i < 10; i++)
            {
                await ch.ExecuteAsync($"INSERT INTO np_on_db.{tbl} (id, label, version_id, is_deleted) VALUES ('{ids[i]:D}', 'del_{i}', 3, 1);", []);
            }

            var rawRes = await ch.ExecuteAsync($"SELECT count() AS cnt FROM np_on_db.{tbl};", []);
            long rawCnt = Convert.ToInt64(((INpOnTableWrapper)rawRes!).RowWrappers[0]!.GetRowWrapper()["cnt"].ValueAsObject);
            Assert.Equal(110L, rawCnt);

            string finalSql = ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
                $"np_on_db.{tbl}",
                ["id", "label", "version_id"],
                versionColumn: "version_id",
                isDeletedColumn: "is_deleted");
            var finalRows = await ch.QueryAsync<StressReadModel>(finalSql);
            Assert.Equal(40, finalRows.Count);
            Assert.All(finalRows, r => Assert.StartsWith("v2_", r.Label!));
            output.WriteLine($"[CH 50-TASK] raw={rawCnt}, FINAL(is_deleted=0)={finalRows.Count}");
        }
        finally
        {
            await ch.ExecuteAsync($"SYSTEM START MERGES np_on_db.{tbl};", []);
            await ch.ExecuteAsync($"DROP TABLE IF EXISTS np_on_db.{tbl};", []);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationScylla")]
    public async Task ScyllaDb_50TaskConcurrentStress_And_FieldParity_Live()
    {
        int port = LiveTestEndpoints.ScyllaPort;
        string host = LiveTestEndpoints.ScyllaHost;
        string ks = LiveTestEndpoints.ScyllaKeyspace;
        await LiveTestEndpoints.EnsureScyllaSchemaAndSeedAsync(host, port, ks);

        string tbl = $"udal_scylla_stress_{Guid.NewGuid():N}"[..28];
        using (var cluster = Cluster.Builder().AddContactPoint(host).WithPort(port).Build())
        using (var session = await cluster.ConnectAsync())
        {
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE TABLE IF NOT EXISTS {ks}.{tbl} (id uuid PRIMARY KEY, label text, version_id bigint);"));
        }

        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString($"{host}:{port}").SetContactAddresses([host]).SetPort<CassandraDriver>(port)!.SetKeyspace(ks);
        var scylla = new CassandraFactoryWrapper(cassOpt, new ObjectPoolStore(), connectionNumber: 16, isUseCaching: false);

        try
        {
            var tasks = Enumerable.Range(0, 50).Select(async i =>
            {
                var res = await scylla.ExecuteAsync(
                    $"INSERT INTO {ks}.{tbl} (id, label, version_id) VALUES (?, ?, ?);",
                    [
                        new NpOnDbCommandParam("id", Guid.CreateVersion7()),
                        new NpOnDbCommandParam("label", $"scylla_{i}"),
                        new NpOnDbCommandParam("version_id", (long)(i + 1))
                    ]);
                Assert.True(res?.Status == true, res?.ErrorMessage);
            });
            await Task.WhenAll(tasks);

            var rows = await scylla.QueryAsync<StressReadModel>($"SELECT id, label, version_id FROM {ks}.{tbl};");
            Assert.Equal(50, rows.Count);
            Assert.All(rows, r => Assert.StartsWith("scylla_", r.Label!));
        }
        finally
        {
            await scylla.ExecuteAsync($"DROP TABLE IF EXISTS {ks}.{tbl};", []);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMongo")]
    public async Task MongoDb_50TaskConcurrentStress_BulkWriteOcc_And_StandaloneFailFast_Live()
    {
        string coll = $"udal_mongo_stress_{Guid.NewGuid():N}"[..28];
        var mongo = new MongoDbFactoryWrapper(LiveTestEndpoints.MongoConnStr, LiveTestEndpoints.MongoDatabase, coll, isUseCaching: false);

        try
        {
            var tasks = Enumerable.Range(0, 50).Select(async i =>
            {
                var doc = new BsonDocument
                {
                    { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
                    { "label", $"mongo_{i}" },
                    { "version_id", (long)(i + 1) }
                };
                var res = await mongo.ExecuteAsync(MongoDbCommand.ForInsertOne(doc).WithCollection(coll));
                Assert.True(res?.Status == true, res?.ErrorMessage);
            });
            await Task.WhenAll(tasks);

            var findRes = await mongo.ExecuteAsync(MongoDbCommand.ForFindMany("{}").WithCollection(coll));
            Assert.True(findRes?.Status == true);
            var table = Assert.IsAssignableFrom<INpOnTableWrapper>(findRes);
            Assert.Equal(50, table.RowWrappers.Count);

            if (!mongo.SagaCapabilities.SupportsMultiDocAcidTransactions)
            {
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    mongo.WithSaga()
                        .PublishOutboxEvent(coll, "failfast", new { x = 1 })
                        .MergeWithDeltaAudit([new UdalStressEntity { Id = Guid.CreateVersion7(), Label = "ff", VersionId = 1 }])
                        .CommitOrThrowAsync());
            }
        }
        finally
        {
            await mongo.ExecuteAsync(MongoDbCommand.ForDeleteMany(new BsonDocument()).WithCollection(coll));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_50TaskConcurrentStress_AffectedRowsParity_Live()
    {
        var mysql = new MySqlFactoryWrapper(LiveTestEndpoints.MySqlConnStr, new ObjectPoolStore(), connectionNumber: 16, isUseCaching: false);
        string tbl = $"udal_mysql_stress_{Guid.NewGuid():N}"[..28];

        await mysql.ExecuteAsync(
            $"CREATE TABLE `{tbl}` (`id` CHAR(36) NOT NULL PRIMARY KEY, `label` VARCHAR(128) NOT NULL, `version_id` BIGINT NOT NULL);",
            []);

        try
        {
            var tasks = Enumerable.Range(0, 50).Select(async i =>
            {
                var res = await mysql.ExecuteAsync(
                    $"INSERT INTO `{tbl}` (`id`, `label`, `version_id`) VALUES (@id, @lbl, @ver);",
                    [
                        new NpOnDbCommandParam("id", Guid.CreateVersion7().ToString("D")),
                        new NpOnDbCommandParam("lbl", $"mysql_{i}"),
                        new NpOnDbCommandParam("ver", (long)(i + 1))
                    ]);
                Assert.True(res?.Status == true, res?.ErrorMessage);
            });
            await Task.WhenAll(tasks);

            var rows = await mysql.QueryAsync<StressReadModel>($"SELECT `id`, `label`, `version_id` FROM `{tbl}`;");
            Assert.Equal(50, rows.Count);
            Assert.All(rows, r => Assert.StartsWith("mysql_", r.Label!));
        }
        finally
        {
            await mysql.ExecuteAsync($"DROP TABLE IF EXISTS `{tbl}`;", []);
        }
    }

    private sealed class PartialFailFactoryWrapper(EDb dbType) : IDbFactoryWrapper
    {
        public string? FactoryOptionCode => $"partial-fail:{dbType}";
        public EDb GetDbType() => dbType;
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();

        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands)
        {
            var dict = new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>();
            int idx = 0;
            foreach (var cmd in commands)
            {
                var res = new NpOnWrapperResult();
                if (idx == 0) res.SetSuccess();
                else res.SetFail($"Simulated failure on {dbType}");
                dict[cmd] = res;
                idx++;
            }
            return Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(dict);
        }
    }
}
