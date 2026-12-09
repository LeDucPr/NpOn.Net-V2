using Cassandra;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Extensions.NpOn.Saga.Reconciliation;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Common.Infrastructures.DbFactories.NpOn.GenericDbFactory;
using Common.Infrastructures.DbFactories.NpOn.GenericDbFactory.FactoryResults;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory.FactoryResults;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using MongoDB.Bson;
using MongoDB.Driver;
using MySqlConnector;
using Npgsql;
using NpOn.Core.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

[Collection("PostgresAndRabbitMqSagaSerial")]
public sealed class MultiEngineSagaLiveIntegrationTests(ITestOutputHelper output)
{
    private static string PostgresConnStr => LiveTestEndpoints.PostgresVerifyConnStr;
    private static string ClickHouseConnStr => LiveTestEndpoints.ClickHouseConnStr;
    private static string MySqlConnStr => LiveTestEndpoints.MySqlConnStr;
    private static string MongoConnStr => LiveTestEndpoints.MongoConnStr;
    private static string ScyllaHost => LiveTestEndpoints.ScyllaHost;
    private static int ScyllaPort => LiveTestEndpoints.ScyllaPort;
    private static string ScyllaKeyspace =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NPON_SCYLLA_KEYSPACE"))
            ? Environment.GetEnvironmentVariable("NPON_SCYLLA_KEYSPACE")!.Trim()
            : (ScyllaPort == 9042 ? "scarlight" : "saga_m3_verify_ks");

    [TableLoader("saga_m3_live_entity")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record M3LiveParityEntity : BaseDomain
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
    }

    [TableLoader("saga_m3_scylla_lwt")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record M3ScyllaLwtEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("last_saga_id")]
        public Guid LastSagaId { get; set; }

        [Field("balance")]
        public long Balance { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationScylla")]
    public async Task TC03_ScyllaDb_PaxosLwt_And_LastSagaIdIdempotency_Live()
    {
        int port = ScyllaPort;
        string ks = ScyllaKeyspace;
        var cluster = Cluster.Builder().AddContactPoint(ScyllaHost).WithPort(port).Build();
        using (var session = await cluster.ConnectAsync())
        {
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE KEYSPACE IF NOT EXISTS {ks} WITH replication = {{'class': 'SimpleStrategy', 'replication_factor': 1}};"));
            await session.ExecuteAsync(new SimpleStatement(
                $"""
                CREATE TABLE IF NOT EXISTS {ks}.saga_m3_scylla_lwt (
                    id uuid PRIMARY KEY,
                    version_id bigint,
                    last_saga_id uuid,
                    balance bigint
                );
                """));
        }

        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString($"{ScyllaHost}:{port}").SetContactAddresses([ScyllaHost]).SetPort<CassandraDriver>(port)!.SetKeyspace(ks);
        var cassFactory = new CassandraFactoryWrapper(cassOpt, isUseCaching: false);

        var entityId = Guid.NewGuid();
        var initial = new M3ScyllaLwtEntity
        {
            Id = entityId,
            VersionId = 0,
            LastSagaId = Guid.NewGuid(),
            Balance = 100
        };

        var insertCommit = await cassFactory.WithSaga()
            .WithoutOutbox()
            .MergeWithDeltaAudit([initial])
            .CommitOrThrowAsync();
        Assert.True(insertCommit.Succeeded);
        Assert.Equal(1, insertCommit.InsertedCount);

        // 4 concurrent LWT writers competing on expectedVersion = 1
        int winners = 0;
        int conflicts = 0;
        var tasks = Enumerable.Range(0, 4).Select(async i =>
        {
            try
            {
                var candidate = new M3ScyllaLwtEntity
                {
                    Id = entityId,
                    VersionId = 1,
                    LastSagaId = Guid.NewGuid(),
                    Balance = 200 + i
                };
                var res = await cassFactory.WithSaga()
                    .WithoutOutbox()
                    .TrackVersion<M3ScyllaLwtEntity>(entityId, 1)
                    .MergeWithDeltaAudit([candidate])
                    .CommitOrThrowAsync();
                if (res.Succeeded)
                    Interlocked.Increment(ref winners);
            }
            catch (SagaConcurrencyConflictException)
            {
                Interlocked.Increment(ref conflicts);
            }
        });

        await Task.WhenAll(tasks);
        Assert.Equal(1, winners);
        Assert.Equal(3, conflicts);

        // Verify ReadVersionAsync & WriteTimeoutException last_saga_id idempotency check
        long? liveVer = await cassFactory.ReadVersionAsync("saga_m3_scylla_lwt", "id", entityId, "version_id");
        Assert.Equal(2L, liveVer);

        Guid? storedSagaId = null;
        using (var rawRes = await cassFactory.ExecuteAsync(
                   "SELECT version_id, last_saga_id FROM saga_m3_scylla_lwt WHERE id = ?",
                   [new NpOnDbCommandParam("id", entityId)]))
        {
            Assert.NotNull(rawRes);
            Assert.True(rawRes.Status);
            var rowRes = rawRes as INpOnTableWrapper;
            Assert.NotNull(rowRes);
            storedSagaId = (Guid?)rowRes!.RawData![0][1];
        }
        Assert.NotNull(storedSagaId);

        // Simulate WriteTimeoutException with matching writerSagaId -> resolves idempotently without conflict
        var idemOutcome = await cassFactory.ResolveWriteTimeoutIdempotencyAsync(
            "saga_m3_scylla_lwt",
            "saga_m3_scylla_lwt",
            "id",
            entityId,
            entityId.ToString("D"),
            "version_id",
            "last_saga_id",
            storedSagaId!.Value,
            expectedVersion: 1,
            new WriteTimeoutException(ConsistencyLevel.LocalSerial, 0, 1, "SIMPLE"));
        Assert.Equal(EMergeClassification.Updated, idemOutcome);

        // Simulate WriteTimeoutException with non-matching writerSagaId -> throws SagaAdapterConflictException
        await Assert.ThrowsAsync<SagaAdapterConflictException>(() =>
            cassFactory.ResolveWriteTimeoutIdempotencyAsync(
                "saga_m3_scylla_lwt",
                "saga_m3_scylla_lwt",
                "id",
                entityId,
                entityId.ToString("D"),
                "version_id",
                "last_saga_id",
                Guid.NewGuid(),
                expectedVersion: 1,
                new WriteTimeoutException(ConsistencyLevel.LocalSerial, 0, 1, "SIMPLE")));

        output.WriteLine($"[TC-03 SCYLLA LWT] Live port {port}: winners={winners}, conflicts={conflicts}, version={liveVer}, last_saga_id={storedSagaId}");
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMongo")]
    public async Task MongoDb_BulkWriteOcc_And_StandaloneMultiDocFailFast_Live()
    {
        const string coll = "saga_m3_live_entity";
        var mongo = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, coll, isUseCaching: false);
        await mongo.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForDeleteMany(new MongoDB.Bson.BsonDocument()).WithCollection(coll));

        var id1 = Guid.NewGuid();
        var ent = new M3LiveParityEntity { Id = id1, VersionId = 1, Balance = 1000, Nickname = "MongoUser" };

        var insRes = await mongo.WithSaga()
            .WithoutOutbox()
            .MergeWithDeltaAudit([ent])
            .CommitOrThrowAsync();
        Assert.Equal(1, insRes.InsertedCount);

        var updEnt = ent with { Balance = 250, Nickname = null };
        var updRes = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<M3LiveParityEntity>(id1, 1)
            .MergeWithDeltaAudit([updEnt])
            .CommitOrThrowAsync();
        Assert.Equal(1, updRes.UpdatedCount);
        Assert.Equal(2L, await mongo.ReadVersionAsync(coll, "id", id1, "version_id"));

        // Stale OCC conflict
        await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            mongo.WithSaga()
                .WithoutOutbox()
                .TrackVersion<M3LiveParityEntity>(id1, 1)
                .MergeWithDeltaAudit([updEnt])
                .CommitOrThrowAsync());

        // Standalone topology must fail fast when multi-doc Outbox is requested
        if (!mongo.SagaCapabilities.SupportsMultiDocAcidTransactions)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                mongo.WithSaga()
                    .PublishOutboxEvent(coll, id1.ToString("D"), new { ok = true })
                    .MergeWithDeltaAudit([updEnt])
                    .CommitOrThrowAsync());
        }

        output.WriteLine($"[MongoDB] Live BulkWrite OCC verified on collection '{coll}' (MultiDocTx={mongo.SagaCapabilities.SupportsMultiDocAcidTransactions}).");
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_BulkMerge_And_ConditionalOcc_Live()
    {
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, isUseCaching: false);
        await mysql.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS `saga_m3_live_entity` (
                `id` CHAR(36) NOT NULL PRIMARY KEY,
                `version_id` BIGINT NOT NULL,
                `balance` BIGINT NOT NULL,
                `nickname` VARCHAR(128) NULL
            );
            TRUNCATE TABLE `saga_m3_live_entity`;
            CREATE TABLE IF NOT EXISTS `saga_outbox` (
                `saga_id` CHAR(36) NOT NULL PRIMARY KEY,
                `entity_type` VARCHAR(128) NOT NULL,
                `key_hash` BIGINT NOT NULL,
                `entity_key` VARCHAR(128) NOT NULL,
                `pre_version` BIGINT NOT NULL,
                `post_version` BIGINT NOT NULL,
                `sequence_number` BIGINT NOT NULL,
                `event_type` VARCHAR(128) NOT NULL,
                `payload_json` TEXT NOT NULL,
                `status` VARCHAR(32) NOT NULL
            );
            TRUNCATE TABLE `saga_outbox`;
            """, []);

        var id1 = Guid.NewGuid();
        var ent = new M3LiveParityEntity { Id = id1, VersionId = 1, Balance = 1000, Nickname = "MySqlUser" };
        var ins = await mysql.WithSaga()
            .MergeWithDeltaAudit([ent])
            .PublishOutboxEvent("saga_m3_live_entity", id1.ToString("D"), new { created = true }, 0, 1)
            .CommitOrThrowAsync();
        Assert.Equal(1, ins.InsertedCount);
        Assert.Equal(1, ins.OutboxInsertedCount);

        var upd = ent with { Balance = 300, Nickname = null };
        var updRes = await mysql.WithSaga()
            .TrackVersion<M3LiveParityEntity>(id1, 1)
            .MergeWithDeltaAudit([upd])
            .CommitOrThrowAsync();
        Assert.Equal(1, updRes.UpdatedCount);
        Assert.Equal(2L, await mysql.ReadVersionAsync("saga_m3_live_entity", "id", id1.ToString("D"), "version_id"));

        // Verify BulkMergeAsync (fixed temp table outside TX + __new alias) works cleanly on MySQL 9.x
        var bulkRes = await mysql.BulkMerge([upd with { Id = Guid.NewGuid(), Balance = 500, Nickname = "BulkMySql" }], isUseDefaultWhenNull: true);
        Assert.NotNull(bulkRes);
        Assert.True(bulkRes.Status, bulkRes.ErrorMessage);

        // Stale OCC conflict
        await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            mysql.WithSaga()
                .TrackVersion<M3LiveParityEntity>(id1, 1)
                .MergeWithDeltaAudit([upd])
                .CommitOrThrowAsync());

        output.WriteLine("[MySQL] Conditional FOR UPDATE OCC + BulkMergeAsync (__new alias) passed.");
    }

    private sealed class SqliteReconcileBulkWrapper(GenericDbDriverFactory factory)
        : BaseDbFactoryWrapper(factory), IBulkCapableFactoryWrapper, ISagaDbAdapter
    {
        public SagaEngineCapabilities SagaCapabilities { get; } = new()
        {
            Engine = EDb.Sqlite,
            MergeSemantics = ESagaMergeSemantics.AtomicUpsertReturning,
            SupportsAcidOcc = true,
            SupportsTransactionalOutbox = false,
            SupportsMultiDocAcidTransactions = false
        };

        public Task<Dictionary<Guid, long>> ReadVersionsAsync(string qualifiedTable, string pkColumn, IEnumerable<Guid> pkValues, string versionColumn = "version_id", CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<long?> ReadVersionAsync(string qualifiedTable, string pkColumn, object pkValue, string versionColumn = "version_id", CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public IBaseNpOnDbCommand? BuildLockCommand(string lockKey) => null;
        public Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(SagaMergeExecutionRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<IReadOnlyList<(string Key, long Version)>?> ReadSnapshotPairsAsync(
            string qualifiedTable,
            string pkColumn,
            string versionColumn,
            string? whereClause = null,
            CancellationToken cancellationToken = default)
        {
            string sql = $"SELECT {pkColumn}, {versionColumn} FROM {qualifiedTable}" +
                         (string.IsNullOrWhiteSpace(whereClause) ? ";" : $" WHERE {whereClause};");
            using var res = await ExecuteAsync(sql, []).ConfigureAwait(false);
            var pairs = new List<(string Key, long Version)>();
            if (res is INpOnTableWrapper table && table.RowWrappers != null)
            {
                foreach (var row in table.RowWrappers.Values)
                {
                    if (row == null) continue;
                    var cells = row.GetRowWrapper();
                    if (!cells.TryGetValue(pkColumn, out var pkCell) || !cells.TryGetValue(versionColumn, out var verCell))
                        continue;
                    string? k = pkCell?.ValueAsObject?.ToString();
                    object? vObj = verCell?.ValueAsObject;
                    if (k != null && vObj != null)
                        pairs.Add((k, Convert.ToInt64(vObj, System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
            return pairs;
        }
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Task<INpOnWrapperResult?> Execute(Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbExecuteCommand command) =>
            ExecuteAsync(command.CommandText, command.Parameters?.ToList() ?? []);
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) =>
            throw new NotSupportedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
        public Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand CommandBuilder<T>(
            IEnumerable<T> domains,
            Common.Extensions.NpOn.CommonEnums.ERepositoryAction actionType,
            bool isUseDefaultWhenNull = false)
            where T : Common.Extensions.NpOn.CommonBaseDomain.BaseDomain => throw new NotSupportedException();
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    [Trait("Category", "IntegrationClickHouse")]
    [Trait("Category", "IntegrationScylla")]
    [Trait("Category", "IntegrationMongo")]
    [Trait("Category", "IntegrationMySql")]
    public async Task TC06_MultiEngineReconciler_ClickHouseFinalVsRawDivergence_And_7EngineParity_Live()
    {
        int scyllaPort = ScyllaPort;
        string ks = ScyllaKeyspace;
        const string tableName = "saga_m3_reconcile_live";
        var pg = new PostgresFactoryWrapper(PostgresConnStr, isUseCaching: false);
        var ch = new ClickHouseFactoryWrapper(ClickHouseConnStr, isUseCaching: false);
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, isUseCaching: false);
        var mongo = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, tableName, isUseCaching: false);
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        string sqlitePath = Path.Combine(Path.GetTempPath(), $"npon_tc06_sqlite_{Guid.CreateVersion7():N}.db");
        var sqliteOpt = new SqliteConnectOptions();
        sqliteOpt.SetConnectionString($"Data Source={sqlitePath};Pooling=False;");
        var sqliteFactory = new GenericDbDriverFactory(EDb.Sqlite, sqliteOpt, connectionNumber: 1);
        var sqlite = new SqliteReconcileBulkWrapper(sqliteFactory);

        var cluster = Cluster.Builder().AddContactPoint(ScyllaHost).WithPort(scyllaPort).Build();
        using (var session = await cluster.ConnectAsync())
        {
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE KEYSPACE IF NOT EXISTS {ks} WITH replication = {{'class': 'SimpleStrategy', 'replication_factor': 1}};"));
            await session.ExecuteAsync(new SimpleStatement($"DROP TABLE IF EXISTS {ks}.{tableName};"));
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE TABLE {ks}.{tableName} (id uuid PRIMARY KEY, version_id bigint);"));
        }
        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString($"{ScyllaHost}:{scyllaPort}").SetContactAddresses([ScyllaHost]).SetPort<CassandraDriver>(scyllaPort)!.SetKeyspace(ks);
        var scylla = new CassandraFactoryWrapper(cassOpt, isUseCaching: false);

        // Setup tables across PG, ClickHouse (ReplacingMergeTree(version_id, is_deleted)), MySQL, DuckDB, SQLite, MongoDB
        await pg.ExecuteAsync($"DROP TABLE IF EXISTS public.{tableName}; CREATE TABLE public.{tableName} (id UUID PRIMARY KEY, version_id BIGINT NOT NULL);", []);
        await ch.ExecuteAsync($"DROP TABLE IF EXISTS {tableName};", []);
        await ch.ExecuteAsync($"CREATE TABLE {tableName} (id UUID, version_id UInt64, is_deleted UInt8) ENGINE = ReplacingMergeTree(version_id, is_deleted) ORDER BY id;", []);
        await mysql.ExecuteAsync($"DROP TABLE IF EXISTS `{tableName}`; CREATE TABLE `{tableName}` (`id` CHAR(36) PRIMARY KEY, `version_id` BIGINT NOT NULL);", []);
        await duck.ExecuteAsync($"CREATE TABLE {tableName} (id UUID PRIMARY KEY, version_id BIGINT NOT NULL);", []);
        await sqlite.ExecuteAsync($"CREATE TABLE {tableName} (id TEXT PRIMARY KEY, version_id INTEGER NOT NULL);", []);
        await mongo.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForDeleteMany(new MongoDB.Bson.BsonDocument()).WithCollection(tableName));

        // Populate 10 active keys at v=3 across all 7 engines (plus stale v=1, v=2 parts + 2 deleted tombstones in ClickHouse)
        var ids = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToArray();
        var deletedId = Guid.NewGuid();

        await ch.ExecuteAsync($"SYSTEM STOP MERGES np_on_db.{tableName};", []);
        try
        {
            foreach (var id in ids)
            {
                await pg.ExecuteAsync($"INSERT INTO public.{tableName} (id, version_id) VALUES (@id, 3);", [new NpOnDbCommandParam("id", id)]);
                await mysql.ExecuteAsync($"INSERT INTO `{tableName}` (`id`, `version_id`) VALUES (@id, 3);", [new NpOnDbCommandParam("id", id.ToString("D"))]);
                await duck.ExecuteAsync($"INSERT INTO {tableName} (id, version_id) VALUES ($id, 3);", [new NpOnDbCommandParam("id", id)]);
                await sqlite.ExecuteAsync($"INSERT INTO {tableName} (id, version_id) VALUES (@id, 3);", [new NpOnDbCommandParam("id", id.ToString("D"))]);
                await scylla.ExecuteAsync($"INSERT INTO {tableName} (id, version_id) VALUES (?, ?);", [new NpOnDbCommandParam("id", id), new NpOnDbCommandParam("v", 3L)]);
                await mongo.ExecuteAsync(
                    Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForInsertOne(
                        new MongoDB.Bson.BsonDocument
                        {
                            { "_id", new MongoDB.Bson.BsonBinaryData(id, MongoDB.Bson.GuidRepresentation.Standard) },
                            { "version_id", 3L }
                        }).WithCollection(tableName));

                // ClickHouse: insert unmerged v=1, v=2, v=3 parts
                for (ulong v = 1; v <= 3; v++)
                {
                    await ch.ExecuteAsync(
                        $"INSERT INTO {tableName} (id, version_id, is_deleted) VALUES ('{id:D}', {v}, 0);", []);
                }
            }

            // ClickHouse tombstone row (v=1 active then v=2 is_deleted=1)
            await ch.ExecuteAsync($"INSERT INTO {tableName} (id, version_id, is_deleted) VALUES ('{deletedId:D}', 1, 0);", []);
            await ch.ExecuteAsync($"INSERT INTO {tableName} (id, version_id, is_deleted) VALUES ('{deletedId:D}', 2, 1);", []);

            var sotConfig = new EngineSnapshotConfig(EDb.Postgres, pg, $"public.{tableName}", "id", "version_id");

            // 1. ClickHouse raw WITHOUT FINAL must fail reconciliation with ReconciliationDivergence (533)
            var rawChConfig = new EngineSnapshotConfig(EDb.ClickHouse, ch, tableName, "id", "version_id", "is_deleted", EnforceClickHouseFinal: false);
            var rawReport = await MultiEngineReconciler.ReconcileAsync(sotConfig, [rawChConfig]);
            Assert.False(rawReport.IsConsistent);
            Assert.Equal(EErrorCode.ReconciliationDivergence, rawReport.ErrorCode);
            output.WriteLine($"[TC-06 RAW CH] Detected divergence: Code={rawReport.ErrorCode} | {rawReport.Divergences[0].Reason}");

            // 2. All 7 engines (PG SoT + CH FINAL, Scylla, Mongo, MySQL, DuckDB, SQLite) must match identically
            var targets = new[]
            {
                new EngineSnapshotConfig(EDb.ClickHouse, ch, tableName, "id", "version_id", "is_deleted", EnforceClickHouseFinal: true),
                new EngineSnapshotConfig(EDb.ScyllaDb, scylla, tableName, "id", "version_id"),
                new EngineSnapshotConfig(EDb.MongoDb, mongo, tableName, "id", "version_id"),
                new EngineSnapshotConfig(EDb.MySql, mysql, tableName, "id", "version_id"),
                new EngineSnapshotConfig(EDb.DuckDb, duck, tableName, "id", "version_id"),
                new EngineSnapshotConfig(EDb.Sqlite, sqlite, tableName, "id", "version_id")
            };

            var fullReport = await MultiEngineReconciler.ReconcileAsync(sotConfig, targets);
            Assert.True(fullReport.IsConsistent, fullReport.Divergences.FirstOrDefault()?.Reason ?? "ok");
            Assert.Equal(EErrorCode.NoErrorCode, fullReport.ErrorCode);
            Assert.Equal(10, fullReport.SourceOfTruth.RowCount);
            Assert.Equal(30, fullReport.SourceOfTruth.VersionSum);
            Assert.Equal(6, fullReport.Targets.Count);

            foreach (var t in fullReport.Targets)
            {
                Assert.Equal(fullReport.SourceOfTruth.RowCount, t.RowCount);
                Assert.Equal(fullReport.SourceOfTruth.VersionSum, t.VersionSum);
                Assert.Equal(fullReport.SourceOfTruth.Checksum, t.Checksum);
                output.WriteLine($"[TC-06 RECONCILE] {t.Engine,-12} | Rows={t.RowCount} | VerSum={t.VersionSum} | Checksum=0x{t.Checksum:X16} | Match=TRUE");
            }
        }
        finally
        {
            await ch.ExecuteAsync($"SYSTEM START MERGES np_on_db.{tableName};", []);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string sfx in new[] { "", "-wal", "-shm" })
            {
                try { if (File.Exists(sqlitePath + sfx)) File.Delete(sqlitePath + sfx); } catch { /* ignore */ }
            }
        }
    }

    [TableLoader("saga_m3_mongo_ignore")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record MongoIgnoreEntity : BaseDomain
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

        [Field("phone_number")]
        [SagaMergeRule(ESagaMergeRule.Overwrite)]
        public string? PhoneNumber { get; set; }

        [Field("secret_note")]
        [SagaIgnore]
        public string? SecretNote { get; set; }
    }

    [TableLoader("saga_m3_scylla_custom_ver")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record M3ScyllaCustomVerEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("custom_ver")]
        [SagaVersion("custom_ver")]
        public long CustomVer { get; set; }

        [Field("last_saga_id")]
        public Guid LastSagaId { get; set; }

        [Field("balance")]
        public long Balance { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMongo")]
    public async Task MongoDb_SagaIgnoreNoOp_PartialBatchConflictAttribution_And_ColdStandaloneProbe_Live()
    {
        const string coll = "saga_m3_mongo_ignore";
        var mongo = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, coll, isUseCaching: false);
        await mongo.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForDeleteMany(new MongoDB.Bson.BsonDocument()).WithCollection(coll));

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var ent1 = new MongoIgnoreEntity { Id = id1, VersionId = 1, Balance = 100, PhoneNumber = "0901238880", SecretNote = "s1" };
        var ent2 = new MongoIgnoreEntity { Id = id2, VersionId = 1, Balance = 200, PhoneNumber = "0901237770", SecretNote = "s2" };

        var ins = await mongo.WithSaga().WithoutOutbox().MergeWithDeltaAudit([ent1, ent2]).CommitOrThrowAsync();
        Assert.Equal(2, ins.InsertedCount);

        // 1. Identical values (including [SagaIgnore]) must be NoOp without mutating DB or bumping version_id
        var noOpUpdate = ent1 with { Balance = 0, SecretNote = "s1" };
        var ignoreRes = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id1, 1)
            .MergeWithDeltaAudit([noOpUpdate])
            .CommitOrThrowAsync();
        Assert.Equal(1, ignoreRes.NoOpCount);
        Assert.Equal(0, ignoreRes.UpdatedCount);
        Assert.Equal(1L, await mongo.ReadVersionAsync(coll, "id", id1, "version_id"));

        // Subsequent OCC update expecting version 1 must still succeed and bump to version 2
        var realUpd1 = ent1 with { Balance = 50, SecretNote = "s1-v2" };
        var updRes1 = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id1, 1)
            .MergeWithDeltaAudit([realUpd1])
            .CommitOrThrowAsync();
        Assert.Equal(1, updRes1.UpdatedCount);
        Assert.Equal(2L, await mongo.ReadVersionAsync(coll, "id", id1, "version_id"));

        // Overwrite with null when isUseDefaultWhenNull: false preserves PhoneNumber; true overwrites to null
        var nullPreserve = new MongoIgnoreEntity { Id = id1, VersionId = 2, Balance = 0, PhoneNumber = null, SecretNote = "s1-v2" };
        var nullPreserveRes = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id1, 2)
            .MergeWithDeltaAudit([nullPreserve], isUseDefaultWhenNull: false)
            .CommitOrThrowAsync();
        Assert.Equal(1, nullPreserveRes.NoOpCount);
        Assert.Equal(2L, await mongo.ReadVersionAsync(coll, "id", id1, "version_id"));

        var nullOverwriteRes = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id1, 2)
            .MergeWithDeltaAudit([nullPreserve], isUseDefaultWhenNull: true)
            .CommitOrThrowAsync();
        Assert.Equal(1, nullOverwriteRes.UpdatedCount);
        Assert.Equal(3L, await mongo.ReadVersionAsync(coll, "id", id1, "version_id"));

        // Bump id2 to version 2, then run partial-batch [id1 (NoOp), id2 (stale expected=1)] -> must blame id2, NOT id1!
        var realUpd2 = ent2 with { Balance = 25 };
        await mongo.WithSaga().WithoutOutbox().TrackVersion<MongoIgnoreEntity>(id2, 1).MergeWithDeltaAudit([realUpd2]).CommitOrThrowAsync();
        Assert.Equal(2L, await mongo.ReadVersionAsync(coll, "id", id2, "version_id"));

        var batchNoOpId1 = new MongoIgnoreEntity { Id = id1, VersionId = 3, Balance = 0, PhoneNumber = null, SecretNote = "s1-v2" };
        var batchConflictId2 = ent2 with { VersionId = 1, Balance = 10 };
        var conflictEx = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            mongo.WithSaga()
                .WithoutOutbox()
                .TrackVersion<MongoIgnoreEntity>(id1, 3)
                .TrackVersion<MongoIgnoreEntity>(id2, 1)
                .MergeWithDeltaAudit([batchNoOpId1, batchConflictId2], isUseDefaultWhenNull: true)
                .CommitOrThrowAsync());
        Assert.Equal(id2.ToString("D"), conflictEx.EntityKey);
        Assert.Equal(1L, conflictEx.ExpectedVersion);
        Assert.Equal(2L, conflictEx.ActualVersion);

        // Cold wrapper (no prior commands) on standalone MongoDB must probe and fail fast with NotSupportedException for Outbox
        var coldMongo = new MongoDbFactoryWrapper(MongoConnStr, "np_on_db", coll, isUseCaching: false);
        if (!coldMongo.SagaCapabilities.SupportsMultiDocAcidTransactions)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                coldMongo.WithSaga()
                    .PublishOutboxEvent(coll, id1.ToString("D"), new { cold = true })
                    .MergeWithDeltaAudit([batchNoOpId1])
                    .CommitOrThrowAsync());
        }

        output.WriteLine("[MongoDB] Verified [SagaIgnore]-only NoOp, Overwrite null parity, partial-batch conflict attribution, and cold standalone probe.");
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationScylla")]
    public async Task ScyllaDb_CustomVersionColumn_LwtConflict_ShouldPopulateActualVersion_Live()
    {
        int port = ScyllaPort;
        string ks = ScyllaKeyspace;
        var cluster = Cluster.Builder().AddContactPoint(ScyllaHost).WithPort(port).Build();
        using (var session = await cluster.ConnectAsync())
        {
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE KEYSPACE IF NOT EXISTS {ks} WITH replication = {{'class': 'SimpleStrategy', 'replication_factor': 1}};"));
            await session.ExecuteAsync(new SimpleStatement(
                $"""
                CREATE TABLE IF NOT EXISTS {ks}.saga_m3_scylla_custom_ver (
                    id uuid PRIMARY KEY,
                    custom_ver bigint,
                    last_saga_id uuid,
                    balance bigint
                );
                """));
        }

        var cassOpt = new CassandraConnectOption();
        cassOpt.SetConnectionString($"{ScyllaHost}:{port}").SetContactAddresses([ScyllaHost]).SetPort<CassandraDriver>(port)!.SetKeyspace(ks);
        var cassFactory = new CassandraFactoryWrapper(cassOpt, isUseCaching: false);

        var id = Guid.NewGuid();
        var ent = new M3ScyllaCustomVerEntity { Id = id, CustomVer = 0, LastSagaId = Guid.NewGuid(), Balance = 100 };

        var ins = await cassFactory.WithSaga().WithoutOutbox().MergeWithDeltaAudit([ent]).CommitOrThrowAsync();
        Assert.Equal(1, ins.InsertedCount);

        // Duplicate IF NOT EXISTS insert -> ActualVersion must be 1 (from custom_ver, not null)
        var dupConflict = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            cassFactory.WithSaga().WithoutOutbox().MergeWithDeltaAudit([ent]).CommitOrThrowAsync());
        Assert.Equal(1L, dupConflict.ActualVersion);

        // Stale update expecting custom_ver = 99 -> ActualVersion must be 1
        var staleConflict = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            cassFactory.WithSaga()
                .WithoutOutbox()
                .TrackVersion<M3ScyllaCustomVerEntity>(id, 99)
                .MergeWithDeltaAudit([ent with { CustomVer = 99, Balance = 300 }])
                .CommitOrThrowAsync());
        Assert.Equal(99L, staleConflict.ExpectedVersion);
        Assert.Equal(1L, staleConflict.ActualVersion);

        output.WriteLine($"[ScyllaDB CustomVersion] Port {port}: duplicate & stale conflicts both returned ActualVersion=1.");
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_MultiConnection_AdvisoryLock_And_OutboxOnlyLockKeys_And_OverwriteNullParity_Live()
    {
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, connectionNumber: 4, isUseCaching: false);
        await mysql.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS `saga_m3_mongo_ignore` (
                `id` CHAR(36) NOT NULL PRIMARY KEY,
                `version_id` BIGINT NOT NULL,
                `balance` BIGINT NOT NULL,
                `phone_number` VARCHAR(64) NULL,
                `secret_note` VARCHAR(128) NULL
            );
            TRUNCATE TABLE `saga_m3_mongo_ignore`;
            CREATE TABLE IF NOT EXISTS `saga_outbox` (
                `saga_id` CHAR(36) NOT NULL PRIMARY KEY,
                `entity_type` VARCHAR(128) NOT NULL,
                `key_hash` BIGINT NOT NULL,
                `entity_key` VARCHAR(128) NOT NULL,
                `pre_version` BIGINT NOT NULL,
                `post_version` BIGINT NOT NULL,
                `sequence_number` BIGINT NOT NULL,
                `event_type` VARCHAR(128) NOT NULL,
                `payload_json` TEXT NOT NULL,
                `status` VARCHAR(32) NOT NULL
            );
            """, []);

        const string mergeLockKey = "m3_mysql_pool_merge_lock";
        const string outboxLockKey = "m3_mysql_pool_outbox_lock";

        var id = Guid.NewGuid();
        var ent = new MongoIgnoreEntity { Id = id, VersionId = 1, Balance = 100, PhoneNumber = "0901238880", SecretNote = "s1" };

        // Run multiple locked merges across pooled connections (connectionNumber = 4)
        var ins = await mysql.WithSaga()
            .WithoutOutbox()
            .WithLock(mergeLockKey)
            .MergeWithDeltaAudit([ent])
            .CommitOrThrowAsync();
        Assert.Equal(1, ins.InsertedCount);

        for (int iter = 1; iter <= 4; iter++)
        {
            var res = await mysql.WithSaga()
                .WithoutOutbox()
                .WithLock(mergeLockKey)
                .TrackVersion<MongoIgnoreEntity>(id, iter)
                .MergeWithDeltaAudit([ent with { VersionId = iter, Balance = 10 }])
                .CommitOrThrowAsync();
            Assert.Equal(1, res.UpdatedCount);
        }

        // Outbox-only with lockKeys must also acquire and release lock on the same connection
        var outboxOnlyRes = await mysql.WithSaga()
            .WithLock(outboxLockKey)
            .PublishOutboxEvent("saga_m3_mongo_ignore", id.ToString("D"), new { outboxOnly = true }, 5, 6)
            .CommitOrThrowAsync();
        Assert.Equal(1, outboxOnlyRes.OutboxInsertedCount);

        // Verify via an independent MySQL connection that BOTH locks are completely free (IS_FREE_LOCK == 1)
        await using (var verifyConn = new MySqlConnection(MySqlConnStr))
        {
            await verifyConn.OpenAsync();
            await using var cmd1 = verifyConn.CreateCommand();
            cmd1.CommandText = "SELECT IS_FREE_LOCK(@k1), IS_FREE_LOCK(@k2);";
            cmd1.Parameters.AddWithValue("@k1", mergeLockKey);
            cmd1.Parameters.AddWithValue("@k2", outboxLockKey);
            await using var reader = await cmd1.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, Convert.ToInt32(reader.GetValue(0)));
            Assert.Equal(1, Convert.ToInt32(reader.GetValue(1)));
        }

        // Verify Overwrite with null parity: isUseDefaultWhenNull=false preserves PhoneNumber; true sets NULL
        var nullReq = new MongoIgnoreEntity { Id = id, VersionId = 5, Balance = 0, PhoneNumber = null, SecretNote = "s1" };
        var preserveRes = await mysql.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id, 5)
            .MergeWithDeltaAudit([nullReq], isUseDefaultWhenNull: false)
            .CommitOrThrowAsync();
        Assert.Equal(1, preserveRes.NoOpCount);

        var overwriteRes = await mysql.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(id, 5)
            .MergeWithDeltaAudit([nullReq], isUseDefaultWhenNull: true)
            .CommitOrThrowAsync();
        Assert.Equal(1, overwriteRes.UpdatedCount);
        Assert.Equal(6L, await mysql.ReadVersionAsync("saga_m3_mongo_ignore", "id", id.ToString("D"), "version_id"));

        output.WriteLine("[MySQL MultiConnection] Verified GET_LOCK/RELEASE_LOCK session affinity (connectionNumber=4), OutboxOnly locks, and Overwrite null parity.");
    }

    private sealed class MidFlightRaceMongoDriver(
        MongoNpOnDbConnectOption option,
        Func<Task> onFirstBulkWriteAsync)
        : MongoDbDriver(option)
    {
        private int _triggered;

        public override async Task<BulkWriteResult<BsonDocument>> ExecBulkWriteRawAsync(
            string collectionName,
            IReadOnlyList<WriteModel<BsonDocument>> models,
            bool isOrdered,
            IClientSessionHandle? session,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _triggered, 1, 0) == 0)
            {
                await onFirstBulkWriteAsync().ConfigureAwait(false);
            }

            return await base.ExecBulkWriteRawAsync(collectionName, models, isOrdered, session, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class MidFlightRaceMongoDriverFactory(
        MongoNpOnDbConnectOption option,
        Func<Task> onFirstBulkWriteAsync)
        : MongoDbDriverFactory(option, connectionNumber: 1)
    {
        protected override NpOnDbConnection InitConnection()
            => new NpOnDbConnection<MongoDbDriver>(new MidFlightRaceMongoDriver((MongoNpOnDbConnectOption)Option!, onFirstBulkWriteAsync));
    }

    private sealed class MidFlightRaceMongoFactoryWrapper : MongoDbFactoryWrapper
    {
        public MidFlightRaceMongoFactoryWrapper(
            string connStr,
            string databaseName,
            string collectionName,
            Func<Task> onFirstBulkWriteAsync)
            : base(CreateFactory(connStr, databaseName, collectionName, onFirstBulkWriteAsync), isUseCaching: false)
        {
        }

        private static MidFlightRaceMongoDriverFactory CreateFactory(
            string connStr,
            string databaseName,
            string collectionName,
            Func<Task> onFirstBulkWriteAsync)
        {
            var opt = new MongoNpOnDbConnectOption();
            opt.SetConnectionString(connStr).SetDatabaseName(databaseName);
            opt.SetCollectionName(collectionName);
            return new MidFlightRaceMongoDriverFactory(opt, onFirstBulkWriteAsync);
        }
    }

    [TableLoader("saga_m3_mongo_midflight_race")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record MongoMidFlightRaceEntity : BaseDomain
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

        [Field("phone_number")]
        [SagaMergeRule(ESagaMergeRule.Overwrite)]
        public string? PhoneNumber { get; set; }

        [Field("secret_note")]
        [SagaIgnore]
        public string? SecretNote { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMongo")]
    public async Task MongoDb_MidFlightPartialBatch_InsertPlusUpdate_And_SameValueUpdate_ConflictAttribution_Live()
    {
        const string coll = "saga_m3_mongo_midflight_race";
        var racer = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, coll, isUseCaching: false);
        await racer.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand
                .ForDeleteMany(new BsonDocument())
                .WithCollection(coll));

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var idNew = Guid.NewGuid();

        var ent1 = new MongoMidFlightRaceEntity { Id = id1, VersionId = 1, Balance = 100, PhoneNumber = "OLD", SecretNote = "s1" };
        var ent2 = new MongoMidFlightRaceEntity { Id = id2, VersionId = 1, Balance = 200, PhoneNumber = "OLD", SecretNote = "s2" };
        var seed = await racer.WithSaga().WithoutOutbox().MergeWithDeltaAudit([ent1, ent2]).CommitOrThrowAsync();
        Assert.Equal(2, seed.InsertedCount);

        // Scenario A: [Insert_idNew, Update_id2] where concurrent writer bumps id2 between FindRawAsync and BulkWrite
        var raceWrapperA = new MidFlightRaceMongoFactoryWrapper(
            MongoConnStr,
            LiveTestEndpoints.MongoDatabase,
            coll,
            async () =>
            {
                await racer.WithSaga()
                    .WithoutOutbox()
                    .TrackVersion<MongoMidFlightRaceEntity>(id2, 1)
                    .MergeWithDeltaAudit([ent2 with { Balance = 10, PhoneNumber = "RACER" }])
                    .CommitOrThrowAsync()
                    .ConfigureAwait(false);
            });

        var entNew = new MongoMidFlightRaceEntity { Id = idNew, VersionId = 1, Balance = 300, PhoneNumber = "NEW", SecretNote = "s3" };
        var updId2A = ent2 with { VersionId = 1, Balance = 50, PhoneNumber = "MINE" };

        var conflictA = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            raceWrapperA.WithSaga()
                .WithoutOutbox()
                .TrackVersion<MongoMidFlightRaceEntity>(id2, 1)
                .MergeWithDeltaAudit([entNew, updId2A])
                .CommitOrThrowAsync());

        Assert.Equal(id2.ToString("D"), conflictA.EntityKey);
        Assert.Equal(1L, conflictA.ExpectedVersion);
        Assert.Equal(2L, conflictA.ActualVersion);
        Assert.Equal(2L, await racer.ReadVersionAsync(coll, "id", id2, "version_id"));

        // Scenario B: [Update_id2_ok, Update_id1_same_val] where concurrent writer bumps id1 to ver=2 with SAME PhoneNumber="SAME"
        var raceWrapperB = new MidFlightRaceMongoFactoryWrapper(
            MongoConnStr,
            LiveTestEndpoints.MongoDatabase,
            coll,
            async () =>
            {
                await racer.WithSaga()
                    .WithoutOutbox()
                    .TrackVersion<MongoMidFlightRaceEntity>(id1, 1)
                    .MergeWithDeltaAudit([ent1 with { Balance = 0, PhoneNumber = "SAME" }])
                    .CommitOrThrowAsync()
                    .ConfigureAwait(false);
            });

        var updId2B = ent2 with { VersionId = 2, Balance = 0, PhoneNumber = "SAME" };
        var updId1B = ent1 with { VersionId = 1, Balance = 0, PhoneNumber = "SAME" };

        var conflictB = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            raceWrapperB.WithSaga()
                .WithoutOutbox()
                .TrackVersion<MongoMidFlightRaceEntity>(id2, 2)
                .TrackVersion<MongoMidFlightRaceEntity>(id1, 1)
                .MergeWithDeltaAudit([updId2B, updId1B])
                .CommitOrThrowAsync());

        Assert.Equal(id1.ToString("D"), conflictB.EntityKey);
        Assert.Equal(1L, conflictB.ExpectedVersion);
        Assert.Equal(2L, conflictB.ActualVersion);
        Assert.Equal(3L, await racer.ReadVersionAsync(coll, "id", id2, "version_id"));
        Assert.Equal(2L, await racer.ReadVersionAsync(coll, "id", id1, "version_id"));

        output.WriteLine("[MongoDB MidFlightRace] Verified deterministic conflict EntityKey & ActualVersion on [Insert, Update] and [Update_ok, Update_same_val].");
    }

    [TableLoader("saga_m3_mysql_ins_race")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record MySqlInsertRaceEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("balance")]
        public long Balance { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_ConcurrentDistinctPk_WithLock_Inserts_ShouldNotDeadlock_And_ReleaseLocks_Live()
    {
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, connectionNumber: 4, isUseCaching: false);
        await mysql.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS `saga_m3_mysql_ins_race` (
                `id` CHAR(36) NOT NULL PRIMARY KEY,
                `version_id` BIGINT NOT NULL,
                `balance` BIGINT NOT NULL
            );
            TRUNCATE TABLE `saga_m3_mysql_ins_race`;
            """, []);

        const string lockKey0 = "m3_mysql_ins_race_0";
        const string lockKey1 = "m3_mysql_ins_race_1";

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async i =>
        {
            string lockKey = (i % 2 == 0) ? lockKey0 : lockKey1;
            var ent = new MySqlInsertRaceEntity
            {
                Id = Guid.NewGuid(),
                VersionId = 1,
                Balance = 100 + i
            };
            await startGate.Task.ConfigureAwait(false);
            var res = await mysql.WithSaga()
                .WithoutOutbox()
                .WithLock(lockKey)
                .MergeWithDeltaAudit([ent])
                .CommitOrThrowAsync()
                .ConfigureAwait(false);
            Assert.Equal(1, res.InsertedCount);
        }).ToArray();

        startGate.SetResult();
        await Task.WhenAll(tasks);

        await using (var verifyConn = new MySqlConnection(MySqlConnStr))
        {
            await verifyConn.OpenAsync();
            await using var cmd = verifyConn.CreateCommand();
            cmd.CommandText = "SELECT (SELECT COUNT(*) FROM `saga_m3_mysql_ins_race`), IS_FREE_LOCK(@k0), IS_FREE_LOCK(@k1);";
            cmd.Parameters.AddWithValue("@k0", lockKey0);
            cmd.Parameters.AddWithValue("@k1", lockKey1);
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(8L, Convert.ToInt64(reader.GetValue(0)));
            Assert.Equal(1, Convert.ToInt32(reader.GetValue(1)));
            Assert.Equal(1, Convert.ToInt32(reader.GetValue(2)));
        }

        output.WriteLine("[MySQL ConcurrentInserts] Verified 8 concurrent WithLock distinct-PK inserts with 0 Error 1213 deadlocks and IS_FREE_LOCK == 1.");
    }

    [TableLoader("saga_t5_mysql_small_merge")]
    public sealed record MySqlSmallMergeEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("name")]
        public string? Name { get; set; }

        [Field("counter")]
        public long Counter { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_SmallBatchMerge_BelowBulkThreshold_ShouldEmitValidOnDuplicateKeyAndSucceed_Live()
    {
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, isUseCaching: false);
        await mysql.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS `saga_t5_mysql_small_merge` (
                `id` CHAR(36) NOT NULL PRIMARY KEY,
                `name` VARCHAR(128) NULL,
                `counter` BIGINT NOT NULL
            );
            TRUNCATE TABLE `saga_t5_mysql_small_merge`;
            """, []);

        var id = Guid.NewGuid();
        var insRes = await mysql.Merge([new MySqlSmallMergeEntity { Id = id, Name = "alpha", Counter = 1 }], isUseDefaultWhenNull: true);
        Assert.NotNull(insRes);
        Assert.True(insRes!.Status, insRes.ErrorMessage);

        var updRes = await mysql.Merge([new MySqlSmallMergeEntity { Id = id, Name = "beta", Counter = 2 }], isUseDefaultWhenNull: true);
        Assert.NotNull(updRes);
        Assert.True(updRes!.Status, updRes.ErrorMessage);

        using var verify = await mysql.ExecuteAsync($"SELECT `name`, `counter` FROM `saga_t5_mysql_small_merge` WHERE `id` = '{id:D}';", []);
        Assert.True(verify?.Status);
        var rows = ((INpOnTableWrapper)verify!).RawData!;
        Assert.Single(rows);
        Assert.Equal("beta", rows[0][0]?.ToString());
        Assert.Equal(2L, Convert.ToInt64(rows[0][1]));
    }

    public sealed class StreamDynamicValModel
    {
        public long Val { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    [Trait("Category", "IntegrationScylla")]
    public async Task Postgres_And_Scylla_SameColumnNameDifferentTypes_ShouldNotPoisonCache_Live()
    {
        // 1. Live Postgres ExecuteAsync (SchemaCache)
        var pg = new PostgresFactoryWrapper(PostgresConnStr, isUseCaching: false);
        using var r1 = await pg.ExecuteAsync("SELECT 1::int4 AS id, 123::int4 AS t5_dyn_col;", []);
        using var r2 = await pg.ExecuteAsync("SELECT 1::int4 AS id, 'abc_text'::text AS t5_dyn_col;", []);
        Assert.True(r1?.Status == true, r1?.ErrorMessage);
        Assert.True(r2?.Status == true, r2?.ErrorMessage);
        Assert.Equal("abc_text", ((INpOnTableWrapper)r2!).RawData![0][1]?.ToString());

        // 2. Live Postgres QueryAsync<T> (StreamReaderCache)
        await using var drv = new Common.Infrastructures.NpOn.PostgresExtCm.Connections.PostgresDriver(
            new Common.Infrastructures.NpOn.PostgresExtCm.Connections.PostgresConnectOption().SetConnectionString(PostgresConnStr));
        await drv.ConnectAsync(CancellationToken.None);
        var s1 = await drv.QueryAsync<StreamDynamicValModel>(new NpOnDbCommand(EDb.Postgres, "SELECT 1::int4 AS val;"));
        var s2 = await drv.QueryAsync<StreamDynamicValModel>(new NpOnDbCommand(EDb.Postgres, "SELECT 9999999999::int8 AS val;"));
        Assert.Single(s1);
        Assert.Equal(1L, s1[0].Val);
        Assert.Single(s2);
        Assert.Equal(9999999999L, s2[0].Val);

        // 3. Live ScyllaDB ExecuteAsync (CassandraResultSetWrapper.SchemaCache)
        var scyllaOpt = new CassandraConnectOption()
            .SetConnectionString($"{ScyllaHost}:{ScyllaPort}")
            .SetContactAddresses([ScyllaHost])
            .SetPort<CassandraDriver>(ScyllaPort)!
            .SetKeyspace(LiveTestEndpoints.ScyllaKeyspace);
        var scylla = new CassandraFactoryWrapper(scyllaOpt, isUseCaching: false);
        await scylla.ExecuteAsync("CREATE TABLE IF NOT EXISTS t5_cache_int (id uuid PRIMARY KEY, payload int);", []);
        await scylla.ExecuteAsync("CREATE TABLE IF NOT EXISTS t5_cache_text (id uuid PRIMARY KEY, payload text);", []);
        Guid id1 = Guid.NewGuid();
        Guid id2 = Guid.NewGuid();
        await scylla.ExecuteAsync($"INSERT INTO t5_cache_int (id, payload) VALUES ({id1:D}, 42);", []);
        await scylla.ExecuteAsync($"INSERT INTO t5_cache_text (id, payload) VALUES ({id2:D}, 'scylla_ok');", []);

        using var sc1 = await scylla.ExecuteAsync($"SELECT id, payload FROM t5_cache_int WHERE id = {id1:D};", []);
        using var sc2 = await scylla.ExecuteAsync($"SELECT id, payload FROM t5_cache_text WHERE id = {id2:D};", []);
        Assert.True(sc1?.Status == true, sc1?.ErrorMessage);
        Assert.True(sc2?.Status == true, sc2?.ErrorMessage);
        Assert.Equal(42, ((INpOnTableWrapper)sc1!).RowWrappers[0]!.GetRowWrapper()["payload"].ValueAsObject);
        Assert.Equal("scylla_ok", ((INpOnTableWrapper)sc2!).RowWrappers[0]!.GetRowWrapper()["payload"].ValueAsObject);
    }

    public enum ELiveMongoUlongRole : ulong
    {
        None = 0,
        HighPrivilege = (ulong)int.MaxValue + 1000UL
    }

    [TableLoader("saga_t5_mongo_enum")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    public sealed record MongoUlongEnumEntity : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("role")]
        public ELiveMongoUlongRole Role { get; set; }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    [Trait("Category", "IntegrationMongo")]
    [Trait("Category", "IntegrationMySql")]
    public async Task CrossEngine_SagaIgnoreOnlyUpdate_And_MongoUlongEnum_Live()
    {
        // 1. PostgreSQL [SagaIgnore]-only update (both SagaPostgresMergeExecutor and PostgresSagaAdapterSupport)
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(PostgresConnStr);
        var pg = new PostgresFactoryWrapper(PostgresConnStr, isUseCaching: false);
        await pg.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS public.saga_m3_mongo_ignore (
                id UUID PRIMARY KEY,
                version_id BIGINT NOT NULL,
                balance BIGINT NOT NULL,
                phone_number VARCHAR(64) NULL,
                secret_note VARCHAR(256) NULL
            );
            TRUNCATE TABLE public.saga_m3_mongo_ignore;
            """, []);

        var pgId1 = Guid.NewGuid();
        var pgInit = new MongoIgnoreEntity { Id = pgId1, VersionId = 1, Balance = 100, PhoneNumber = "0901112222", SecretNote = "s1" };
        await pg.WithSaga().WithoutOutbox().MergeWithDeltaAudit([pgInit]).CommitOrThrowAsync();

        var pgIgnoreOnly = pgInit with { Balance = 0, SecretNote = "s2" };
        var pgUpdRes = await pg.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(pgId1, 1)
            .MergeWithDeltaAudit([pgIgnoreOnly])
            .CommitOrThrowAsync();
        Assert.Equal(1, pgUpdRes.UpdatedCount);
        Assert.Equal(0, pgUpdRes.NoOpCount);
        Assert.Single(pgUpdRes.MergeOutcomes);
        Assert.Equal(EMergeClassification.Updated, pgUpdRes.MergeOutcomes[0].Classification);
        Assert.Empty(pgUpdRes.MergeOutcomes[0].Deltas);
        Assert.Null(pgUpdRes.MergeOutcomes[0].ChangedFieldsJson);
        Assert.Equal(2L, await pg.ReadVersionAsync("public.saga_m3_mongo_ignore", "id", pgId1, "version_id"));
        using (var pgCheck = await pg.ExecuteAsync($"SELECT secret_note FROM public.saga_m3_mongo_ignore WHERE id = '{pgId1:D}';", []))
        {
            Assert.Equal("s2", ((INpOnTableWrapper)pgCheck!).RawData![0][0]?.ToString());
        }

        // Also test SagaPostgresMergeExecutor directly for [SagaIgnore]-only update
        var pgId2 = Guid.NewGuid();
        var pgExecInit = new MongoIgnoreEntity { Id = pgId2, VersionId = 1, Balance = 50, PhoneNumber = "0903334444", SecretNote = "e1" };
        await SagaPostgresMergeExecutor.ExecuteMergeWithDeltaAuditAsync(pg, [pgExecInit], emitOutbox: false);
        var pgExecOutcomes = await SagaPostgresMergeExecutor.ExecuteMergeWithDeltaAuditAsync(
            pg,
            [pgExecInit with { Balance = 0, SecretNote = "e2" }],
            expectedVersions: new Dictionary<Guid, long> { [pgId2] = 1L },
            emitOutbox: false);
        Assert.Single(pgExecOutcomes);
        Assert.Equal(EMergeClassification.Updated, pgExecOutcomes[0].Classification);
        Assert.Empty(pgExecOutcomes[0].Deltas);
        Assert.Equal(2L, await pg.ReadVersionAsync("public.saga_m3_mongo_ignore", "id", pgId2, "version_id"));

        // 2. MongoDB [SagaIgnore]-only update + ulong enum > Int32.MaxValue
        const string mongoColl = "saga_m3_mongo_ignore";
        var mongo = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, mongoColl, isUseCaching: false);
        await mongo.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForDeleteMany(new BsonDocument()).WithCollection(mongoColl));

        var mId = Guid.NewGuid();
        var mInit = new MongoIgnoreEntity { Id = mId, VersionId = 1, Balance = 100, PhoneNumber = "0905556666", SecretNote = "m1" };
        await mongo.WithSaga().WithoutOutbox().MergeWithDeltaAudit([mInit]).CommitOrThrowAsync();
        var mUpd = await mongo.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(mId, 1)
            .MergeWithDeltaAudit([mInit with { Balance = 0, SecretNote = "m2" }])
            .CommitOrThrowAsync();
        Assert.Equal(1, mUpd.UpdatedCount);
        Assert.Equal(0, mUpd.NoOpCount);
        Assert.Empty(mUpd.MergeOutcomes[0].Deltas);
        Assert.Equal(2L, await mongo.ReadVersionAsync(mongoColl, "id", mId, "version_id"));
        using (var mCheck = await mongo.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand
                .ForFindOne(new BsonDocument("_id", new BsonBinaryData(mId, GuidRepresentation.Standard)))
                .WithCollection(mongoColl)))
        {
            Assert.True(mCheck?.Status == true);
            Assert.Equal("m2", ((INpOnTableWrapper)mCheck!).RowWrappers[0]!.GetRowWrapper()["secret_note"].ValueAsObject?.ToString());
        }

        const string enumColl = "saga_t5_mongo_enum";
        var mongoEnum = new MongoDbFactoryWrapper(MongoConnStr, LiveTestEndpoints.MongoDatabase, enumColl, isUseCaching: false);
        await mongoEnum.ExecuteAsync(
            Common.Infrastructures.NpOn.MongoDbExtCm.Bsons.MongoDbCommand.ForDeleteMany(new BsonDocument()).WithCollection(enumColl));
        var enumEnt = new MongoUlongEnumEntity { Id = Guid.NewGuid(), VersionId = 1, Role = ELiveMongoUlongRole.HighPrivilege };
        var enumRes = await mongoEnum.WithSaga().WithoutOutbox().MergeWithDeltaAudit([enumEnt]).CommitOrThrowAsync();
        Assert.Equal(1, enumRes.InsertedCount);

        // 3. MySQL [SagaIgnore]-only update
        var mysql = new MySqlFactoryWrapper(MySqlConnStr, isUseCaching: false);
        await mysql.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS `saga_m3_mongo_ignore` (
                `id` CHAR(36) NOT NULL PRIMARY KEY,
                `version_id` BIGINT NOT NULL,
                `balance` BIGINT NOT NULL,
                `phone_number` VARCHAR(64) NULL,
                `secret_note` VARCHAR(256) NULL
            );
            TRUNCATE TABLE `saga_m3_mongo_ignore`;
            """, []);
        var myId = Guid.NewGuid();
        var myInit = new MongoIgnoreEntity { Id = myId, VersionId = 1, Balance = 100, PhoneNumber = "0907778888", SecretNote = "my1" };
        await mysql.WithSaga().WithoutOutbox().MergeWithDeltaAudit([myInit]).CommitOrThrowAsync();
        var myUpd = await mysql.WithSaga()
            .WithoutOutbox()
            .TrackVersion<MongoIgnoreEntity>(myId, 1)
            .MergeWithDeltaAudit([myInit with { Balance = 0, SecretNote = "my2" }])
            .CommitOrThrowAsync();
        Assert.Equal(1, myUpd.UpdatedCount);
        Assert.Equal(0, myUpd.NoOpCount);
        Assert.Empty(myUpd.MergeOutcomes[0].Deltas);
        Assert.Equal(2L, await mysql.ReadVersionAsync("saga_m3_mongo_ignore", "id", myId.ToString("D"), "version_id"));
        using (var myCheck = await mysql.ExecuteAsync($"SELECT `secret_note` FROM `saga_m3_mongo_ignore` WHERE `id` = '{myId:D}';", []))
        {
            Assert.Equal("my2", ((INpOnTableWrapper)myCheck!).RawData![0][0]?.ToString());
        }
    }
}
