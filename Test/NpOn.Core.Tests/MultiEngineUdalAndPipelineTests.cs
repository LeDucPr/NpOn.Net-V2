using System.Globalization;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.PostgresExtCm.Results;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonScope;
using Common.Extensions.NpOn.CommonScope.Interfaces;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Extensions.NpOn.Saga.CommonScope;
using Common.Extensions.NpOn.Saga.Reconciliation;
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
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Results;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

[Collection("DriverGcBenchmarks")]
public sealed class MultiEngineUdalAndPipelineTests(ITestOutputHelper output)
{
    [TableLoader("m3_saga_test_entity")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = true, EmitAuditByDefault = true)]
    [SagaOutbox("m3.test")]
    public sealed record M3SagaTestEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("balance")]
        [SagaMergeRule(ESagaMergeRule.IncrementOnUpdate)]
        public long Balance { get; set; }

        [Field("nickname")]
        [SagaMergeRule(ESagaMergeRule.PreserveExistingWhenNull)]
        public string? Nickname { get; set; }

        [Field("tier")]
        [SagaMergeRule(ESagaMergeRule.ImmutableOnUpdate)]
        public string Tier { get; set; } = "FREE";

        [Field("phone_number")]
        [SagaMask(ESagaMaskMode.KeepLast4)]
        public string? PhoneNumber { get; set; }

        [Field("secret_note")]
        [SagaIgnore]
        public string? SecretNote { get; set; }
    }

    [Fact]
    public void All8Engines_SagaCapabilities_ShouldMatchArchitecturalMatrix()
    {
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

        ISagaDbAdapter[] adapters = [pg, yb, mssql, mysql, ch, cass, duck, mongo];
        Assert.Equal(8, adapters.Length);

        Assert.Equal(ESagaMergeSemantics.AtomicUpsertReturning, pg.SagaCapabilities.MergeSemantics);
        Assert.True(pg.SagaCapabilities.SupportsAcidOcc);
        Assert.True(pg.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.AtomicUpsertReturning, yb.SagaCapabilities.MergeSemantics);
        Assert.True(yb.SagaCapabilities.SupportsAcidOcc);

        Assert.Equal(ESagaMergeSemantics.AtomicMergeOutput, mssql.SagaCapabilities.MergeSemantics);
        Assert.True(mssql.SagaCapabilities.SupportsReturningDelta);
        Assert.True(mssql.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.ConditionalUpsertWithPreRead, mysql.SagaCapabilities.MergeSemantics);
        Assert.True(mysql.SagaCapabilities.SupportsAcidOcc);
        Assert.True(mysql.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.AppendOnlyVersioned, ch.SagaCapabilities.MergeSemantics);
        Assert.False(ch.SagaCapabilities.SupportsAcidOcc);
        Assert.False(ch.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.LightweightTransactionCas, cass.SagaCapabilities.MergeSemantics);
        Assert.True(cass.SagaCapabilities.SupportsAcidOcc);
        Assert.False(cass.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.StagingTransactionUpsert, duck.SagaCapabilities.MergeSemantics);
        Assert.True(duck.SagaCapabilities.SupportsAcidOcc);
        Assert.True(duck.SagaCapabilities.SupportsMultiDocAcidTransactions);

        Assert.Equal(ESagaMergeSemantics.DocumentBulkWriteCas, mongo.SagaCapabilities.MergeSemantics);
        Assert.True(mongo.SagaCapabilities.SupportsAcidOcc);
        Assert.False(mongo.SagaCapabilities.SupportsMultiDocAcidTransactions); // Standalone before replica-set probe
    }

    [Fact]
    public async Task NonAcidAndUnsupportedEngines_ShouldFailFast_WithNotSupportedException()
    {
        var ch = new ClickHouseFactoryWrapper("Host=localhost;Port=8123;Database=np_on_db;User=default;Password=password;", isUseCaching: false);
        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString("127.0.0.1").SetKeyspace("ks");
        var cass = new CassandraFactoryWrapper(cassOpt, isUseCaching: false);
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);

        var entity = new M3SagaTestEntity
        {
            Id = Guid.NewGuid(),
            VersionId = 1,
            Balance = 100
        };

        // ClickHouse: Fail-Fast when OCC or Outbox is requested
        var chOccEx = await Assert.ThrowsAsync<NotSupportedException>(() =>
            ch.WithSaga()
                .MergeWithDeltaAudit([entity])
                .CommitOrThrowAsync());
        Assert.Contains("ClickHouse", chOccEx.Message, StringComparison.OrdinalIgnoreCase);

        // Cassandra/Scylla: Fail-Fast when multi-partition Outbox or advisory lock is requested
        var cassOutboxEx = await Assert.ThrowsAsync<NotSupportedException>(() =>
            cass.WithSaga()
                .MergeWithDeltaAudit([entity])
                .CommitOrThrowAsync());
        Assert.Contains("multi-document ACID", cassOutboxEx.Message, StringComparison.OrdinalIgnoreCase);

        var cassLockEx = await Assert.ThrowsAsync<NotSupportedException>(() =>
            cass.WithSaga()
                .WithoutOutbox()
                .WithLock("order:1")
                .Merge([entity])
                .CommitOrThrowAsync());
        Assert.Contains("advisory lock", cassLockEx.Message, StringComparison.OrdinalIgnoreCase);

        // DuckDB: Fail-Fast when advisory lock is requested
        var duckLockEx = await Assert.ThrowsAsync<NotSupportedException>(() =>
            duck.WithSaga()
                .WithLock("order:1")
                .Merge([entity])
                .CommitOrThrowAsync());
        Assert.Contains("advisory lock", duckLockEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OverloadResolution_IPostgresFactoryWrapper_And_IBulkCapableFactoryWrapper_ShouldHaveZeroAmbiguity()
    {
        IPostgresFactoryWrapper pgTyped = new PostgresFactoryWrapper("Host=localhost;Port=5432;Database=account;Username=postgres;Password=password;", isUseCaching: false);
        IBulkCapableFactoryWrapper pgAsBulk = pgTyped;
        IBulkCapableFactoryWrapper duckAsBulk = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);

        Assert.NotNull(pgTyped.WithSaga(Guid.NewGuid()));
        Assert.NotNull(pgAsBulk.WithSaga("actor-1"));
        Assert.NotNull(duckAsBulk.WithSaga(Guid.NewGuid()));

        var r1 = new CommonResponse();
        await pgTyped.WithOccRetryAsync(r1, _ => { r1.SetSuccess(); return Task.CompletedTask; }, maxRetries: 1, conflictMessage: "c1");
        Assert.True(r1.Status);

        var r2 = new CommonResponse();
        await duckAsBulk.WithOccRetryAsync(r2, _ => { r2.SetSuccess(); return Task.CompletedTask; }, maxRetries: 1, conflictMessage: "c2");
        Assert.True(r2.Status);

        var r3 = new CommonResponse();
        bool ok = await duckAsBulk.WithSagaRetryAsync(r3, () => Task.CompletedTask, maxRetries: 1, conflictMessage: "c3");
        Assert.True(ok);
    }

    [Fact]
    public async Task NpOnDbFactoryRegistry_ShouldSupport_YugaBytePg_MySql_DuckDb_Sqlite()
    {
        var registry = new NpOnDbFactoryRegistry(
        [
            new YugaByteProviderRegistration(),
            new MySqlProviderRegistration(),
            new DuckDbProviderRegistration(),
            new SqliteProviderRegistration()
        ]);

        var ybFactory = registry.CreateDriverFactory(EDb.YugaBytePg, new YugaByteConnectOption().SetConnectionString("Host=localhost;Port=5433;Username=yb;Password=yb;"), 0);
        Assert.Equal(EDb.YugaBytePg, ybFactory.GetDbType());

        var mysqlFactory = registry.CreateDriverFactory(EDb.MySql, new MySqlConnectOption().SetConnectionString("Server=localhost;Database=np_on_db;Uid=root;Pwd=root;"), 0);
        Assert.Equal(EDb.MySql, mysqlFactory.GetDbType());

        var duckFactory = registry.CreateDriverFactory(EDb.DuckDb, new DuckDbConnectOptions().SetConnectionString("DataSource=:memory:"), 1);
        Assert.Equal(EDb.DuckDb, duckFactory.GetDbType());
        await duckFactory.OpenConnections(1);
        Assert.IsType<DuckDbDriver>(duckFactory.FirstValidConnection?.Driver);

        var sqliteFactory = registry.CreateDriverFactory(EDb.Sqlite, new SqliteConnectOptions().SetConnectionString("Data Source=:memory:"), 1);
        Assert.Equal(EDb.Sqlite, sqliteFactory.GetDbType());
        await sqliteFactory.OpenConnections(1);
        Assert.IsType<SqliteDriver>(sqliteFactory.FirstValidConnection?.Driver);
    }

    [Fact]
    public async Task MssqlMergeOutputSql_And_YugaByte40001Translation_And_CreateFailResult_ShouldBeValid()
    {
        var req = new SagaMergeExecutionRequest
        {
            TableName = "m3_saga_test_entity",
            QualifiedTableName = "public.m3_saga_test_entity",
            PrimaryKeyColumn = "id",
            VersionColumn = "version_id",
            HasNumericVersion = true,
            UseOcc = true,
            EmitOutbox = true,
            Columns =
            [
                new SagaMergeColumnSpec("id", typeof(Guid), true, false, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite),
                new SagaMergeColumnSpec("version_id", typeof(long), false, true, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite),
                new SagaMergeColumnSpec("balance", typeof(long), false, false, false, ESagaMaskMode.None, ESagaMergeRule.IncrementOnUpdate),
                new SagaMergeColumnSpec("nickname", typeof(string), false, false, false, ESagaMaskMode.None, ESagaMergeRule.PreserveExistingWhenNull)
            ],
            Entities =
            [
                new SagaMergeEntityRequest("k1", 1L, Guid.NewGuid(), Guid.NewGuid(), 1L, [Guid.NewGuid(), 1L, 50L, "nick"])
            ]
        };

        string tsql = MssqlFactoryWrapper.BuildSagaMergeOutputSql(req, "#stg", out _, out _);
        Assert.Contains("MERGE INTO [dbo].[m3_saga_test_entity] AS T", tsql);
        Assert.Contains("WHEN MATCHED AND (S.[__expected_ver] IS NULL OR T.[version_id] = S.[__expected_ver])", tsql);
        Assert.Contains("OUTPUT $action AS [__action]", tsql);
        Assert.Contains("DELETED.[version_id]", tsql);
        Assert.Contains("INSERTED.[version_id]", tsql);

        // YugaByte 40001 serialization conflict translation + WithOccRetryAsync retry
        var yb = new YugaByteFactoryWrapper("Host=localhost;Port=5433;Username=yb;Password=yb;", isUseCaching: false);
        var raftConflict = new PostgresException("could not serialize access due to concurrent update", "ERROR", "ERROR", "40001");
        Assert.True(YugaByteFactoryWrapper.IsRaftSerializationConflict(raftConflict));
        var translated = YugaByteFactoryWrapper.TranslateConflictIfSerializationFailure(raftConflict, "acc", "k1", 1L);
        Assert.IsType<SagaAdapterConflictException>(translated);

        int attempts = 0;
        var retryResp = new CommonResponse();
        await yb.WithOccRetryAsync(retryResp, _ =>
        {
            attempts++;
            if (attempts == 1)
                throw translated;
            retryResp.SetSuccess();
            return Task.CompletedTask;
        }, maxRetries: 2);
        Assert.True(retryResp.Status);
        Assert.Equal(2, attempts);

        // Verify YugaByteDriver.CreateFailResult override returns YugaByteResultSetWrapper
        await using var ybDriver = new TestableYugaByteDriver(new YugaByteConnectOption().SetConnectionString("Host=localhost;Port=5433;Username=yb;Password=yb;"));
        using var failRes = ybDriver.ExposeFailResult(new InvalidOperationException("yb error"));
        Assert.IsType<YugaByteResultSetWrapper>(failRes);
        Assert.False(failRes.Status);
    }

    private sealed class TestableYugaByteDriver(INpOnConnectOption option) : YugaByteDriver(option)
    {
        public INpOnWrapperResult ExposeFailResult(Exception ex) => CreateFailResult(ex);
    }

    [Fact]
    public void ClickHouse_BuildReplacingMergeTreeFinalQuery_ShouldEnforceFinalAndValidateIdentifiers()
    {
        string finalSql = ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
            "public.saga_m3_ch",
            ["id", "version", "balance"],
            whereClause: "tenant_id = 1",
            versionColumn: "version",
            isDeletedColumn: "is_deleted",
            useArgMax: false);

        Assert.Equal("SELECT id, version, balance FROM saga_m3_ch FINAL WHERE is_deleted = 0 AND (tenant_id = 1)", finalSql);

        string argMaxSql = ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
            "saga_m3_ch",
            ["id", "version", "balance"],
            useArgMax: true,
            primaryKeyColumn: "id");
        Assert.Contains("argMax(balance, version) AS balance", argMaxSql);
        Assert.Contains("HAVING argMax(is_deleted, version) = 0", argMaxSql);

        Assert.Throws<ArgumentException>(() =>
            ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery("bad; DROP TABLE x", ["id"]));
    }

    [Fact]
    public async Task DuckDb_InMemory_WithSaga_MergeDelta_Outbox_OccConflict_And_Retry_ShouldWorkEndToEnd()
    {
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        await duck.ExecuteAsync("""
            CREATE TABLE m3_saga_test_entity (
                id UUID PRIMARY KEY,
                version_id BIGINT NOT NULL,
                balance BIGINT NOT NULL,
                nickname VARCHAR,
                tier VARCHAR NOT NULL,
                phone_number VARCHAR,
                secret_note VARCHAR
            );
            CREATE TABLE saga_outbox (
                saga_id UUID PRIMARY KEY,
                entity_type VARCHAR NOT NULL,
                key_hash BIGINT NOT NULL,
                entity_key VARCHAR NOT NULL,
                pre_version BIGINT NOT NULL,
                post_version BIGINT NOT NULL,
                sequence_number BIGINT NOT NULL,
                event_type VARCHAR NOT NULL,
                payload_json VARCHAR NOT NULL,
                status VARCHAR NOT NULL
            );
            """, []);

        var auditChannel = new SagaAuditChannel(128);
        var accessor = new SagaRuntimeAccessor(new SagaRuntimeContext(auditChannel: auditChannel));

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();

        var initial = new[]
        {
            new M3SagaTestEntity { Id = id1, VersionId = 1, Balance = 1000, Nickname = "Alice", Tier = "GOLD", PhoneNumber = "0901238880", SecretNote = "s1" },
            new M3SagaTestEntity { Id = id2, VersionId = 1, Balance = 500, Nickname = "Bob", Tier = "SILVER", PhoneNumber = "0901237770", SecretNote = "s2" },
            new M3SagaTestEntity { Id = id3, VersionId = 1, Balance = 200, Nickname = "Charlie", Tier = "FREE", PhoneNumber = "0901236660", SecretNote = "s3" }
        };

        var insertCommit = await duck.WithSaga(Guid.NewGuid(), accessor)
            .MergeWithDeltaAudit(initial)
            .CommitOrThrowAsync();

        Assert.True(insertCommit.Succeeded);
        Assert.Equal(3, insertCommit.InsertedCount);
        Assert.Equal(3, insertCommit.OutboxInsertedCount);
        Assert.Equal(3, insertCommit.AuditEnqueuedCount);

        // Update 2 entities + 1 true NoOp (id3)
        var updates = new[]
        {
            new M3SagaTestEntity { Id = id1, VersionId = 1, Balance = 250, Nickname = null, Tier = "PLATINUM_IGNORED", PhoneNumber = "0901239999", SecretNote = "s1-changed" },
            new M3SagaTestEntity { Id = id2, VersionId = 1, Balance = 100, Nickname = "Bob2", Tier = "PLATINUM_IGNORED", PhoneNumber = "0901237770", SecretNote = "s2" },
            new M3SagaTestEntity { Id = id3, VersionId = 1, Balance = 0, Nickname = null, Tier = "PLATINUM_IGNORED", PhoneNumber = "0901236660", SecretNote = "s3" }
        };

        var updateCommit = await duck.WithSaga("user-op", accessor)
            .TrackVersions<M3SagaTestEntity>(updates)
            .MergeWithDeltaAudit(updates)
            .CommitOrThrowAsync();

        Assert.Equal(2, updateCommit.UpdatedCount);
        Assert.Equal(1, updateCommit.NoOpCount);
        Assert.Equal(2, updateCommit.OutboxInsertedCount);

        var o1 = Assert.Single(updateCommit.MergeOutcomes, o => o.EntityKey == id1.ToString("D"));
        Assert.Equal(EMergeClassification.Updated, o1.Classification);
        Assert.Equal(1L, o1.FromVersion);
        Assert.Equal(2L, o1.ToVersion);
        Assert.Contains(o1.Deltas, d => d.ColumnName == "balance" && Convert.ToInt64(d.OldValue) == 1000L && Convert.ToInt64(d.NewValue) == 1250L);
        Assert.Contains(o1.Deltas, d => d.ColumnName == "phone_number" && (string?)d.OldValue == "******8880" && (string?)d.NewValue == "******9999");
        Assert.DoesNotContain(o1.Deltas, d => d.ColumnName == "tier");
        Assert.DoesNotContain(o1.Deltas, d => d.ColumnName == "secret_note");

        // Verify OCC conflict rolls back cleanly with zero leaked outbox rows
        using (var outboxBeforeRaw = await duck.ExecuteAsync("SELECT COUNT(*) FROM saga_outbox;", []))
        {
            var outboxBefore = outboxBeforeRaw as INpOnTableWrapper;
            long countBefore = Convert.ToInt64(outboxBefore!.RawData![0][0]);
            Assert.Equal(5L, countBefore);
        }

        await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            duck.WithSaga("user-op", accessor)
                .TrackVersion<M3SagaTestEntity>(id1, 1) // DB is at version 2
                .MergeWithDeltaAudit([updates[0]])
                .CommitOrThrowAsync());

        using (var outboxAfterRaw = await duck.ExecuteAsync("SELECT COUNT(*) FROM saga_outbox;", []))
        {
            var outboxAfter = outboxAfterRaw as INpOnTableWrapper;
            Assert.Equal(5L, Convert.ToInt64(outboxAfter!.RawData![0][0]));
        }

        // Verify MultiEngineReconciler against DuckDB in-memory
        var snap = await MultiEngineReconciler.CaptureSnapshotAsync(
            new EngineSnapshotConfig(EDb.DuckDb, duck, "m3_saga_test_entity", "id", "version_id"));
        Assert.Equal(3, snap.RowCount);
        Assert.Equal(5L, snap.VersionSum); // 2 + 2 + 1 = 5
        output.WriteLine($"[DuckDB] Snapshot Rows={snap.RowCount}, VersionSum={snap.VersionSum}, Checksum=0x{snap.Checksum:X16}");
    }

    [Fact]
    public async Task NpOnDbTransactionPipeline_And_CommonService_ShouldSurfaceFailuresEvenWithRefreshAfterInvoke()
    {
        // 1. Command returning Status = false in ExecuteWithTransaction dictionary
        var failingWrapper = new FakeTransactionDbFactoryWrapper(
            _ =>
            {
                var r = new NpOnWrapperResult();
                r.SetFail("Simulated SQL constraint violation");
                return Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(
                    new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>
                    {
                        [new NpOnDbCommand(EDb.Postgres, "UPDATE t SET x = 1")] = r
                    });
            });

        var svc = new TestCommonService();
        var resp = await svc.RunPipelineAsync(failingWrapper);
        Assert.False(resp.Status);
        Assert.Equal(EErrorCode.InternalExceptions, resp.ErrorCode);
        Assert.DoesNotContain("Simulated SQL constraint violation", resp.Message ?? string.Empty);

        // Verify pipeline object itself retains failure details even with SetRefreshAfterInvoke(true)
        var retainedPipeline = new NpOnDbTransactionPipeline()
            .SetRefreshAfterInvoke(true)
            .Register(failingWrapper)
            .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE t SET x = 1"));
        await retainedPipeline.Invoke();
        Assert.Empty(retainedPipeline.Commands);
        Assert.False(retainedPipeline.IsCompleted);
        Assert.Equal("Simulated SQL constraint violation", retainedPipeline.ErrorMessage);
        var retainedEx = await Assert.ThrowsAsync<InvalidOperationException>(() => retainedPipeline.InvokeOrThrowAsync());
        Assert.Equal("Simulated SQL constraint violation", retainedEx.Message);

        // 2. Exception thrown directly by ExecuteWithTransaction (must NOT be swallowed by NpOnBaseTransactionPipeline)
        var throwingWrapper = new FakeTransactionDbFactoryWrapper(
            _ => throw new InvalidOperationException("Connection dropped mid-tx"));

        var respThrow = await svc.RunPipelineAsync(throwingWrapper);
        Assert.False(respThrow.Status);
        Assert.Equal(EErrorCode.InternalExceptions, respThrow.ErrorCode);
        Assert.DoesNotContain("Connection dropped mid-tx", respThrow.Message ?? string.Empty);

        // 3. InvokeOrThrowAsync throws directly
        var directPipeline = new NpOnDbTransactionPipeline()
            .Register(throwingWrapper)
            .Register(new NpOnDbCommand(EDb.Postgres, "SELECT 1"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => directPipeline.InvokeOrThrowAsync());
        Assert.Equal("Connection dropped mid-tx", ex.Message);

        // 3b. Validation failure with LastException == null surfaces controlled pipeline message
        var emptyCmdPipeline = new NpOnDbTransactionPipeline()
            .SetRefreshAfterInvoke(true)
            .Register(failingWrapper);
        var emptyCmdResp = await svc.RunCustomPipelineAsync(emptyCmdPipeline);
        Assert.False(emptyCmdResp.Status);
        Assert.Null(emptyCmdPipeline.LastException);
        Assert.Contains("Commands is null or empty", emptyCmdResp.Message);

        // 4. SagaTransactionPipelineAdapter inside NpOnPipelineScope surfaces OCC 409 cleanly
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        await duck.ExecuteAsync("""
            CREATE TABLE m3_saga_test_entity (
                id UUID PRIMARY KEY,
                version_id BIGINT NOT NULL,
                balance BIGINT NOT NULL,
                nickname VARCHAR,
                tier VARCHAR NOT NULL,
                phone_number VARCHAR,
                secret_note VARCHAR
            );
            CREATE TABLE saga_outbox (
                saga_id UUID PRIMARY KEY,
                entity_type VARCHAR NOT NULL,
                key_hash BIGINT NOT NULL,
                entity_key VARCHAR NOT NULL,
                pre_version BIGINT NOT NULL,
                post_version BIGINT NOT NULL,
                sequence_number BIGINT NOT NULL,
                event_type VARCHAR NOT NULL,
                payload_json VARCHAR NOT NULL,
                status VARCHAR NOT NULL
            );
            """, []);

        var ent = new M3SagaTestEntity { Id = Guid.NewGuid(), VersionId = 1, Balance = 10, Tier = "FREE" };
        var okResp = await svc.RunSagaScopeAsync(duck.WithSaga().MergeWithDeltaAudit([ent]));
        Assert.True(okResp.Status);

        var conflictResp = await svc.RunSagaScopeAsync(
            duck.WithSaga().TrackVersion<M3SagaTestEntity>(ent.Id, 99).MergeWithDeltaAudit([ent]));
        Assert.False(conflictResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, conflictResp.ErrorCode);
    }

    [Fact]
    public void MultiEngineReconciler_CompareSnapshots_ShouldReturnReconciliationDivergence533_OnMismatch()
    {
        var id1 = Guid.NewGuid().ToString("D");
        var id2 = Guid.NewGuid().ToString("D");

        var sotRows = new List<(string, long)> { (id1, 3), (id2, 3) };
        var sot = new EngineSnapshotStats(EDb.Postgres, "tbl", 2, 6, MultiEngineReconciler.ComputeChecksum(sotRows), false, sotRows);

        // Reversed order must yield identical checksum
        var matchingTargetRows = new List<(string, long)> { (id2, 3), (id1, 3) };
        var matchingTarget = new EngineSnapshotStats(EDb.ClickHouse, "tbl", 2, 6, MultiEngineReconciler.ComputeChecksum(matchingTargetRows), true, matchingTargetRows);

        var okReport = MultiEngineReconciler.CompareSnapshots(sot, [matchingTarget]);
        Assert.True(okReport.IsConsistent);
        Assert.Equal(EErrorCode.NoErrorCode, okReport.ErrorCode);
        Assert.Empty(okReport.Divergences);

        // Unmerged ClickHouse raw rows (extra stale version rows) must trigger ReconciliationDivergence (533)
        var rawDivergentRows = new List<(string, long)> { (id1, 1), (id1, 2), (id1, 3), (id2, 3) };
        var rawTarget = new EngineSnapshotStats(EDb.ClickHouse, "tbl", 4, 9, MultiEngineReconciler.ComputeChecksum(rawDivergentRows), false, rawDivergentRows);

        var divReport = MultiEngineReconciler.CompareSnapshots(sot, [rawTarget]);
        Assert.False(divReport.IsConsistent);
        Assert.Equal(EErrorCode.ReconciliationDivergence, divReport.ErrorCode);
        Assert.Single(divReport.Divergences);
    }

    private sealed class TestCommonService() : CommonService(NullLogger<CommonService>.Instance)
    {
        public Task<CommonResponse> RunPipelineAsync(IDbFactoryWrapper factory) =>
            CommonProcess(async (response, scope) =>
            {
                await scope!.Next(
                    new NpOnDbTransactionPipeline()
                        .SetRefreshAfterInvoke(true)
                        .Register(factory)
                        .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE t SET x = 1")));
                await scope.Next(null);
                response.SetSuccess();
            });

        public Task<CommonResponse> RunCustomPipelineAsync(INpOnBaseTransactionPipeline pipeline) =>
            CommonProcess(async (response, scope) =>
            {
                await scope!.Next(pipeline);
                await scope.Next(null);
                response.SetSuccess();
            });

        public Task<CommonResponse> RunSagaScopeAsync(SagaTransactionBuilder builder) =>
            CommonProcess(async (response, scope) =>
            {
                await scope!.WithSagaStep(builder);
                await scope!.Next(null);
                response.SetSuccess();
            });
    }

    private sealed class FakeTransactionDbFactoryWrapper(
        Func<IEnumerable<IBaseNpOnDbCommand>, Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>> txHandler) : IDbFactoryWrapper
    {
        public string? FactoryOptionCode => "fake";
        public EDb GetDbType() => EDb.Postgres;
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => Task.FromResult<INpOnWrapperResult?>(null);
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => Task.FromResult<INpOnWrapperResult?>(null);
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => Task.FromResult<INpOnWrapperResult?>(null);
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => Task.FromResult(new List<T>());
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => Task.FromResult(new List<T>());
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => Task.FromResult<INpOnWrapperResult?>(null);
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => txHandler(commands);
    }

    [Fact]
    public async Task MongoDb_Cold_ResolveCapabilitiesAsync_ReplicaSetVsStandalone_ShouldProbeBeforeEnforce()
    {
        // 1. Cold ReplicaSet MongoDB wrapper (FirstValidConnection == null initially)
        var rsDriver = new FakeProbeMongoDriver(isReplicaSet: true);
        var rsFactory = new FakeMongoDriverFactory(rsDriver);
        var coldRsWrapper = new TestableMongoDbFactoryWrapper(rsFactory);

        Assert.Null(rsFactory.FirstValidConnection);
        Assert.False(coldRsWrapper.SagaCapabilities.SupportsMultiDocAcidTransactions);

        var commitRes = await coldRsWrapper.WithSaga()
            .PublishOutboxEvent("m3_rs_entity", Guid.NewGuid().ToString("D"), new { ok = true })
            .CommitOrThrowAsync();

        Assert.True(commitRes.Succeeded);
        Assert.Equal(1, commitRes.OutboxInsertedCount);
        Assert.True(rsDriver.ProbeCount >= 1);
        Assert.True(coldRsWrapper.SagaCapabilities.SupportsMultiDocAcidTransactions);

        // 2. Cold Standalone MongoDB wrapper must still fail fast with NotSupportedException AFTER probing
        var standaloneDriver = new FakeProbeMongoDriver(isReplicaSet: false);
        var standaloneFactory = new FakeMongoDriverFactory(standaloneDriver);
        var coldStandaloneWrapper = new TestableMongoDbFactoryWrapper(standaloneFactory);

        Assert.Null(standaloneFactory.FirstValidConnection);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            coldStandaloneWrapper.WithSaga()
                .PublishOutboxEvent("m3_standalone_entity", Guid.NewGuid().ToString("D"), new { ok = true })
                .CommitOrThrowAsync());
        Assert.True(standaloneDriver.ProbeCount >= 1);
        Assert.False(coldStandaloneWrapper.SagaCapabilities.SupportsMultiDocAcidTransactions);
    }

    [Fact]
    public async Task NpOnPipelineScope_MultiStepFailure_InvokeOrThrowAsync_And_ErrorCodeForwarding_ShouldNotMaskFailures()
    {
        // 1. Step1=Fail (with Data["ErrorCode"]) followed by Step2=OK -> CommonProcess must report Step1's failure and ErrorCode!
        var step1Ex = new InvalidOperationException("Step1 OCC conflict");
        step1Ex.Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
        var step1Wrapper = new FakeTransactionDbFactoryWrapper(_ =>
        {
            var r = new NpOnWrapperResult();
            r.SetFail(step1Ex);
            return Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(
                new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>
                {
                    [new NpOnDbCommand(EDb.Postgres, "UPDATE t SET x = 1")] = r
                });
        });

        var step2Wrapper = new FakeTransactionDbFactoryWrapper(_ =>
        {
            var r = new NpOnWrapperResult();
            r.SetSuccess();
            return Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(
                new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>
                {
                    [new NpOnDbCommand(EDb.Postgres, "UPDATE t SET y = 2")] = r
                });
        });

        var svc = new MultiStepTestCommonService();
        var multiResp = await svc.RunTwoStepAsync(step1Wrapper, step2Wrapper);
        Assert.False(multiResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, multiResp.ErrorCode);
        Assert.Contains("Step1 OCC conflict", multiResp.Message);

        // 2. Post-Invoke InvokeOrThrowAsync() when SetRefreshAfterInvoke(true) cleared _commands
        var directEx = new InvalidOperationException("Inner constraint violation");
        directEx.Data["ErrorCode"] = EErrorCode.OutboxRelayMaxRetriesExceeded;
        var directFailingWrapper = new FakeTransactionDbFactoryWrapper(_ => throw directEx);

        var pipeline = new NpOnDbTransactionPipeline()
            .SetRefreshAfterInvoke(true)
            .Register(directFailingWrapper)
            .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE t SET z = 3"));

        await pipeline.Invoke();
        Assert.Empty(pipeline.Commands);
        Assert.False(pipeline.IsCompleted);
        Assert.Equal(EErrorCode.OutboxRelayMaxRetriesExceeded, pipeline.ErrorCode);

        var rethrown = await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.InvokeOrThrowAsync());
        Assert.Equal("Inner constraint violation", rethrown.Message);
        Assert.DoesNotContain("Commands is null or empty", rethrown.Message, StringComparison.OrdinalIgnoreCase);

        // 3. Direct Data["ErrorCode"] forwarding through NpOnDbTransactionPipeline wrapper result
        var singleStepResp = await new TestCommonService().RunPipelineAsync(step1Wrapper);
        Assert.False(singleStepResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, singleStepResp.ErrorCode);
    }

    private sealed class MultiStepTestCommonService() : CommonService(NullLogger<CommonService>.Instance)
    {
        public Task<CommonResponse> RunTwoStepAsync(IDbFactoryWrapper step1, IDbFactoryWrapper step2) =>
            CommonProcess(async (response, scope) =>
            {
                await scope!.Next(
                    new NpOnDbTransactionPipeline()
                        .SetRefreshAfterInvoke(true)
                        .Register(step1)
                        .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE t SET x = 1")));
                await scope.Next(
                    new NpOnDbTransactionPipeline()
                        .SetRefreshAfterInvoke(true)
                        .Register(step2)
                        .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE t SET y = 2")));
                await scope.Next(null);
                response.SetSuccess();
            });
    }

    private sealed class TestableMongoDbFactoryWrapper(IDbDriverFactory factory)
        : MongoDbFactoryWrapper(factory, isUseCaching: false);

    private sealed class FakeMongoDriverFactory(FakeProbeMongoDriver driver)
        : BaseDbDriverFactory(
            EDb.MongoDb,
            CreateMongoTestOption(),
            connectionNumber: 1)
    {
        protected override NpOnDbConnection InitConnection() => new NpOnDbConnection<MongoDbDriver>(driver);
    }

    private sealed class FakeProbeMongoDriver(bool isReplicaSet)
        : MongoDbDriver(CreateMongoTestOption())
    {
        private bool _connected;
        public int ProbeCount { get; private set; }
        public override bool IsValidSession => _connected;
        public override bool IsReplicaSetOrSharded => _connected && isReplicaSet;

        public override Task ConnectAsync(CancellationToken cancellationToken)
        {
            _connected = true;
            return Task.CompletedTask;
        }

        public override Task<bool> ProbeSupportsMultiDocTransactionsAsync(CancellationToken cancellationToken = default)
        {
            ProbeCount++;
            _connected = true;
            return Task.FromResult(isReplicaSet);
        }

        public override Task<TResult> ExecuteInTransactionAsync<TResult>(
            Func<IMongoDatabase, IClientSessionHandle, CancellationToken, Task<TResult>> action,
            CancellationToken cancellationToken = default)
        {
            if (!isReplicaSet)
                throw new NotSupportedException("Standalone topology does not support multi-document ACID transactions.");

            if (typeof(TResult) == typeof(int))
                return Task.FromResult((TResult)(object)1);

            throw new NotSupportedException("Only outbox-only count test is simulated.");
        }
    }

    private static MongoNpOnDbConnectOption CreateMongoTestOption()
    {
        var opt = new MongoNpOnDbConnectOption();
        opt.SetConnectionString("mongodb://localhost:27017");
        opt.SetDatabaseName("np_on_db");
        return opt;
    }

    [Fact]
    public void CommonApiResponse_ProtoBufRoundTrip_And_UtcServerTime_ShouldPreserveAllFields()
    {
        var nonGeneric = new CommonApiResponse();
        nonGeneric.SetFail("Conflict detected", EErrorCode.ConcurrencyConflict);
        nonGeneric.Version = 3;
        nonGeneric.TotalRow = 17;

        Assert.True(DateTime.TryParse(nonGeneric.ServerTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTime));
        Assert.True(Math.Abs((DateTime.UtcNow - parsedTime).TotalSeconds) < 10);

        byte[] bytes = ProtoBufMode.ProtoBufSerialize(nonGeneric);
        var roundTripped = ProtoBufMode.ProtoBufDeserialize<CommonApiResponse>(bytes);
        Assert.NotNull(roundTripped);
        Assert.False(roundTripped!.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, roundTripped.ErrorCode);
        Assert.Contains("Conflict detected", roundTripped.ErrorMessages);
        Assert.Equal(3, roundTripped.Version);
        Assert.Equal(17, roundTripped.TotalRow);
        Assert.Equal(nonGeneric.ServerTime, roundTripped.ServerTime);
        Assert.Equal(nonGeneric.ServerTimeUtc, roundTripped.ServerTimeUtc);

        var generic = new CommonApiResponse<string> { Data = "payload-ok", Version = 2, TotalRow = 1 };
        generic.SetSuccess();
        Assert.True(DateTime.TryParse(generic.ServerTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var genTime));
        Assert.True(Math.Abs((DateTime.UtcNow - genTime).TotalSeconds) < 10);

        byte[] genBytes = ProtoBufMode.ProtoBufSerialize(generic);
        var genRoundTripped = ProtoBufMode.ProtoBufDeserialize<CommonApiResponse<string>>(genBytes);
        Assert.NotNull(genRoundTripped);
        Assert.True(genRoundTripped!.Status);
        Assert.Equal("payload-ok", genRoundTripped.Data);
    }

    [Fact]
    public async Task CommonService_ExceptionMapping_ShouldMapDomainAndTransportCodes_AndSanitizeUnknown()
    {
        var svc = new ExceptionMappingTestCommonService();

        var occResp = await svc.RunNonGenericAsync(() => throw new SagaConcurrencyConflictException(ESagaEntityType.Account, "k1", 4));
        Assert.False(occResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, occResp.ErrorCode);

        var adapterResp = await svc.RunGenericAsync(() => throw new SagaAdapterConflictException("accounts", "k2", 7));
        Assert.False(adapterResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, adapterResp.ErrorCode);

        var deferredResp = await svc.RunGenericAsync(() =>
            throw new SagaInboxDeferredException("Deferred out-of-order message m-1 for Account/k1."));
        Assert.False(deferredResp.Status);
        Assert.Equal(EErrorCode.InboxCausalityGapDeadLetter, deferredResp.ErrorCode);

        var deepDeferredResp = await svc.RunGenericAsync(() =>
            throw new InvalidOperationException("outer", new Exception("mid", new SagaInboxDeferredException("deep deferred"))));
        Assert.False(deepDeferredResp.Status);
        Assert.Equal(EErrorCode.InboxCausalityGapDeadLetter, deepDeferredResp.ErrorCode);

        var aggDeferredResp = await svc.RunGenericAsync(() =>
            throw new AggregateException("batch", new InvalidOperationException("unrelated"), new SagaInboxDeferredException("agg deferred")));
        Assert.False(aggDeferredResp.Status);
        Assert.Equal(EErrorCode.InboxCausalityGapDeadLetter, aggDeferredResp.ErrorCode);

        var deepOccResp = await svc.RunGenericAsync(() =>
            throw new InvalidOperationException("outer", new Exception("mid", new SagaConcurrencyConflictException(ESagaEntityType.Account, "k-deep", 5))));
        Assert.False(deepOccResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, deepOccResp.ErrorCode);

        var aggOccResp = await svc.RunGenericAsync(() =>
            throw new AggregateException("batch", new InvalidOperationException("unrelated"), new SagaConcurrencyConflictException(ESagaEntityType.Account, "k-agg", 6)));
        Assert.False(aggOccResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, aggOccResp.ErrorCode);

        var cancelResp = await svc.RunGenericAsync(() => throw new OperationCanceledException("cancelled"));
        Assert.Equal(EErrorCode.GrpcCancelled, cancelResp.ErrorCode);

        var timeoutResp = await svc.RunGenericAsync(() => throw new TimeoutException("timed out"));
        Assert.Equal(EErrorCode.GrpcDeadlineExceeded, timeoutResp.ErrorCode);

        var notSuppResp = await svc.RunGenericAsync(() => throw new NotSupportedException("No ACID OCC on ClickHouse"));
        Assert.Equal(EErrorCode.GrpcUnimplemented, notSuppResp.ErrorCode);

        var unauthResp = await svc.RunGenericAsync(() => throw new UnauthorizedAccessException("bad token"));
        Assert.Equal(EErrorCode.Unauthorized, unauthResp.ErrorCode);

        var argResp = await svc.RunGenericAsync(() => throw new ArgumentException("missing id"));
        Assert.Equal(EErrorCode.NullRequestExceptions, argResp.ErrorCode);

        var unknownResp = await svc.RunGenericAsync(() => throw new InvalidOperationException("SECRET_PG_CONNECTION_STRING_LEAK"));
        Assert.False(unknownResp.Status);
        Assert.Equal(EErrorCode.InternalExceptions, unknownResp.ErrorCode);
        Assert.DoesNotContain("SECRET_PG_CONNECTION_STRING_LEAK", unknownResp.Message ?? string.Empty);

        // Pipeline-scoped failure where ErrorCode is null and LastException is SagaAdapterConflictException
        var failingWrapper = new FakeTransactionDbFactoryWrapper(_ => throw new SagaAdapterConflictException("tbl", "k3", 9));
        var pipelineResp = await svc.RunPipelineDirectAsync(failingWrapper);
        Assert.False(pipelineResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, pipelineResp.ErrorCode);

        // Multi-level & AggregateException wrapped SagaConcurrencyConflictException inside pipeline
        var aggPipelineWrapper = new FakeTransactionDbFactoryWrapper(_ =>
            throw new AggregateException("tx-batch", new InvalidOperationException("wrapper", new SagaConcurrencyConflictException(ESagaEntityType.Account, "k4", 10))));
        var aggPipelineResp = await svc.RunPipelineDirectAsync(aggPipelineWrapper);
        Assert.False(aggPipelineResp.Status);
        Assert.Equal(EErrorCode.ConcurrencyConflict, aggPipelineResp.ErrorCode);

        // Raw SQL leakage regression check on NpOnDbTransactionPipeline
        var sqlLeakWrapper = new FakeTransactionDbFactoryWrapper(_ =>
            throw new InvalidOperationException("SELECT * FROM secret_tbl failed"));
        var sqlLeakResp = await svc.RunPipelineDirectAsync(sqlLeakWrapper);
        Assert.False(sqlLeakResp.Status);
        Assert.Equal(EErrorCode.InternalExceptions, sqlLeakResp.ErrorCode);
        Assert.DoesNotContain("SELECT", sqlLeakResp.Message ?? string.Empty);
        Assert.DoesNotContain("secret_tbl", sqlLeakResp.Message ?? string.Empty);

        // Raw SQL leakage regression check on SagaTransactionPipelineAdapter
        var missingTableDuck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        var sagaLeakResp = await new TestCommonService().RunSagaScopeAsync(
            missingTableDuck.WithSaga().MergeWithDeltaAudit([new M3SagaTestEntity { Id = Guid.NewGuid(), VersionId = 1, Balance = 1, Tier = "FREE" }]));
        Assert.False(sagaLeakResp.Status);
        Assert.Equal(EErrorCode.InternalExceptions, sagaLeakResp.ErrorCode);
        Assert.DoesNotContain("m3_saga_test_entity", sagaLeakResp.Message ?? string.Empty);
        Assert.DoesNotContain("SELECT", sagaLeakResp.Message ?? string.Empty);
    }

    [Fact]
    public void AccountService_ObjectPoolStore_PostgresResultSetWrapper_PreAllocation_ShouldWarmPool()
    {
        var store = new ObjectPoolStore().PreAllocate(() => new PostgresResultSetWrapper(), 10);
        int factoryCalls = 0;
        var pool = store.GetPool(() =>
        {
            factoryCalls++;
            return new PostgresResultSetWrapper();
        });

        var rented = new List<PostgresResultSetWrapper>(10);
        for (int i = 0; i < 10; i++)
            rented.Add(pool.Get());

        Assert.Equal(0, factoryCalls);
        foreach (var item in rented)
            pool.Return(item);
    }

    private sealed class ExceptionMappingTestCommonService() : CommonService(NullLogger<CommonService>.Instance)
    {
        public Task<CommonResponse> RunNonGenericAsync(Action action) =>
            CommonProcess(_ =>
            {
                action();
                return Task.CompletedTask;
            });

        public Task<CommonResponse<string>> RunGenericAsync(Action action) =>
            CommonProcess<string>(_ =>
            {
                action();
                return Task.CompletedTask;
            });

        public Task<CommonResponse> RunPipelineDirectAsync(IDbFactoryWrapper wrapper) =>
            CommonProcess(async (_, scope) =>
            {
                await scope!.Next(
                    new NpOnDbTransactionPipeline()
                        .Register(wrapper)
                        .Register(new NpOnDbCommand(EDb.Postgres, "UPDATE tbl SET v = 1")));
                await scope.Next(null);
            });
    }

    private sealed class NonAdapterBulkSqliteWrapper(SqliteDriverFactory factory)
        : BaseDbFactoryWrapper(factory), IBulkCapableFactoryWrapper
    {
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class RowWrappersOnlyTableResult : NpOnWrapperResult, INpOnTableWrapper
    {
        public RowWrappersOnlyTableResult(IReadOnlyDictionary<int, INpOnRowWrapper?> rows)
        {
            RowWrappers = rows;
            SetSuccess();
        }

        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers { get; }
        public INpOnCollectionWrapper CollectionWrappers => throw new NotImplementedException();
        public IReadOnlyList<object[]>? RawData => null;
    }

    private sealed class FakeRowWrappersRepository(INpOnWrapperResult resultToReturn) : IBulkCapableFactoryWrapper
    {
        public string? FactoryOptionCode => "fake-rowwrappers";
        public EDb GetDbType() => EDb.MongoDb;
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => Task.FromResult<INpOnWrapperResult?>(resultToReturn);
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task MultiEngineReconciler_NonSagaAdapterSqliteRowWrappers_And_MongoIdFallback_ShouldReconcileAccurately()
    {
        string sqlitePath = Path.Combine(Path.GetTempPath(), $"npon_reconcile_rw_{Guid.NewGuid():N}.db");
        try
        {
            var sqliteOpt = new SqliteConnectOptions();
            sqliteOpt.SetConnectionString($"Data Source={sqlitePath};Pooling=False;");
            var sqliteFactory = new SqliteDriverFactory(sqliteOpt, connectionNumber: 2);
            var nonAdapterWrapper = new NonAdapterBulkSqliteWrapper(sqliteFactory);

            await nonAdapterWrapper.ExecuteAsync(
                "CREATE TABLE reconcile_rw_test (id TEXT PRIMARY KEY, version_id INTEGER NOT NULL);", []);

            var expectedPairs = new List<(string Key, long Version)>();
            for (int i = 1; i <= 3; i++)
            {
                string key = Guid.NewGuid().ToString("D");
                long ver = i * 2L;
                expectedPairs.Add((key, ver));
                await nonAdapterWrapper.ExecuteAsync(
                    $"INSERT INTO reconcile_rw_test (id, version_id) VALUES ('{key}', {ver});", []);
            }

            // CaptureSnapshotAsync must fall back to table.RowWrappers when table.RawData is null
            var sqliteSnap = await MultiEngineReconciler.CaptureSnapshotAsync(
                new EngineSnapshotConfig(EDb.Sqlite, nonAdapterWrapper, "reconcile_rw_test", "id", "version_id"));
            Assert.Equal(3, sqliteSnap.RowCount);
            Assert.Equal(12L, sqliteSnap.VersionSum);
            Assert.Equal(MultiEngineReconciler.ComputeChecksum(expectedPairs), sqliteSnap.Checksum);

            // Reconcile against matching SoT pairs
            var sotSnap = new EngineSnapshotStats(
                EDb.Postgres, "reconcile_rw_test", 3, 12L,
                MultiEngineReconciler.ComputeChecksum(expectedPairs), false, expectedPairs);
            var report = MultiEngineReconciler.CompareSnapshots(sotSnap, [sqliteSnap]);
            Assert.True(report.IsConsistent);

            // Verify EDb.MongoDb "_id" fallback via RowWrappers when PrimaryKeyColumn ("id") is absent
            var mongoRows = new Dictionary<int, INpOnRowWrapper?>();
            for (int i = 0; i < expectedPairs.Count; i++)
            {
                var pair = expectedPairs[i];
                mongoRows[i] = new MockRowWrapper(new Dictionary<string, INpOnCell>
                {
                    ["_id"] = new NpOnCell<string>(pair.Key, System.Data.DbType.String, "string", true),
                    ["VERSION_ID"] = new NpOnCell<long>(pair.Version, System.Data.DbType.Int64, "int64")
                });
            }
            var mongoRepo = new FakeRowWrappersRepository(new RowWrappersOnlyTableResult(mongoRows));
            var mongoSnap = await MultiEngineReconciler.CaptureSnapshotAsync(
                new EngineSnapshotConfig(EDb.MongoDb, mongoRepo, "reconcile_rw_test", "id", "version_id"));
            Assert.Equal(3, mongoSnap.RowCount);
            Assert.Equal(12L, mongoSnap.VersionSum);
            Assert.Equal(sqliteSnap.Checksum, mongoSnap.Checksum);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string sfx in new[] { "", "-wal", "-shm" })
            {
                try { if (File.Exists(sqlitePath + sfx)) File.Delete(sqlitePath + sfx); } catch { }
            }
        }
    }

    [TableLoader("duck_t5_parity")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record DuckDbParityEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("title")]
        [SagaMergeRule(ESagaMergeRule.Overwrite)]
        public string? Title { get; set; }

        [Field("secret_note")]
        [SagaIgnore]
        public string? SecretNote { get; set; }
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task DuckDb_SagaIgnoreOnlyUpdate_And_IsUseDefaultWhenNullFalse_ShouldPersistAndPreserve()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"npon_duck_t5_{Guid.NewGuid():N}.duckdb");
        try
        {
            var duck = new DuckDbFactoryWrapper($"Data Source={dbPath}", isUseCaching: false);
            await duck.ExecuteAsync("""
                CREATE TABLE duck_t5_parity (
                    id UUID PRIMARY KEY,
                    version_id BIGINT NOT NULL,
                    title VARCHAR NULL,
                    secret_note VARCHAR NULL
                );
                """, []);

            var id = Guid.NewGuid();
            var initial = new DuckDbParityEntity { Id = id, VersionId = 1, Title = "Original", SecretNote = "s1" };
            var ins = await duck.WithSaga().WithoutOutbox().MergeWithDeltaAudit([initial]).CommitOrThrowAsync();
            Assert.Equal(1, ins.InsertedCount);

            // 1. BUG-T5-07: IsUseDefaultWhenNull = false on Overwrite with Title = null must preserve "Original"
            var preserveReq = new DuckDbParityEntity { Id = id, VersionId = 1, Title = null, SecretNote = "s1" };
            var preserveRes = await duck.WithSaga()
                .WithoutOutbox()
                .TrackVersion<DuckDbParityEntity>(id, 1)
                .MergeWithDeltaAudit([preserveReq], isUseDefaultWhenNull: false)
                .CommitOrThrowAsync();
            Assert.Equal(1, preserveRes.NoOpCount);
            Assert.Equal(0, preserveRes.UpdatedCount);

            using (var check1 = await duck.ExecuteAsync($"SELECT title, version_id FROM duck_t5_parity WHERE id = '{id:D}';", []))
            {
                Assert.True(check1?.Status);
                var row = ((INpOnTableWrapper)check1!).RawData![0];
                Assert.Equal("Original", row[0]?.ToString());
                Assert.Equal(1L, Convert.ToInt64(row[1]));
            }

            // 2. BUG-T5-06: Mutating ONLY [SagaIgnore] SecretNote must persist, bump version, and exclude SecretNote from Delta Audit
            var ignoreOnlyReq = new DuckDbParityEntity { Id = id, VersionId = 1, Title = "Original", SecretNote = "s2" };
            var ignoreOnlyRes = await duck.WithSaga()
                .WithoutOutbox()
                .TrackVersion<DuckDbParityEntity>(id, 1)
                .MergeWithDeltaAudit([ignoreOnlyReq], isUseDefaultWhenNull: true)
                .CommitOrThrowAsync();
            Assert.Equal(1, ignoreOnlyRes.UpdatedCount);
            Assert.Equal(0, ignoreOnlyRes.NoOpCount);
            Assert.Single(ignoreOnlyRes.MergeOutcomes);
            Assert.Equal(EMergeClassification.Updated, ignoreOnlyRes.MergeOutcomes[0].Classification);
            Assert.Empty(ignoreOnlyRes.MergeOutcomes[0].Deltas);
            Assert.Null(ignoreOnlyRes.MergeOutcomes[0].ChangedFieldsJson);

            using (var check2 = await duck.ExecuteAsync($"SELECT secret_note, version_id FROM duck_t5_parity WHERE id = '{id:D}';", []))
            {
                Assert.True(check2?.Status);
                var row = ((INpOnTableWrapper)check2!).RawData![0];
                Assert.Equal("s2", row[0]?.ToString());
                Assert.Equal(2L, Convert.ToInt64(row[1]));
            }
        }
        finally
        {
            foreach (string sfx in new[] { "", ".wal" })
            {
                try { if (File.Exists(dbPath + sfx)) File.Delete(dbPath + sfx); } catch { }
            }
        }
    }

    public enum EUlongBigFlag : ulong
    {
        Zero = 0,
        AboveInt32Max = (ulong)int.MaxValue + 500UL,
        AboveInt64Max = (ulong)long.MaxValue + 7UL
    }

    [Fact]
    public void MongoDb_ToBsonValue_UlongEnumAboveInt32Max_ShouldNotOverflow()
    {
        var toBsonMethod = typeof(MongoDbFactoryWrapper).GetMethod(
            "ToBsonValue",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        var v1 = (BsonValue)toBsonMethod.Invoke(null, [EUlongBigFlag.AboveInt32Max])!;
        Assert.Equal(BsonType.Int64, v1.BsonType);
        Assert.Equal((long)EUlongBigFlag.AboveInt32Max, v1.AsInt64);

        var v2 = (BsonValue)toBsonMethod.Invoke(null, [EUlongBigFlag.AboveInt64Max])!;
        Assert.Equal(BsonType.Decimal128, v2.BsonType);
        Assert.Equal((decimal)(ulong)EUlongBigFlag.AboveInt64Max, Decimal128.ToDecimal(v2.AsDecimal128));
    }
}
