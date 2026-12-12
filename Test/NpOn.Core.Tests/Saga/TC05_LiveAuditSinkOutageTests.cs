using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Npgsql;
using NpOn.Core.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests.Saga;

[Collection("PostgresAndRabbitMqSagaSerial")]
[Trait("Category", "Integration")]
[Trait("Category", "IntegrationLive")]
[Trait("Category", "IntegrationPostgres")]
[Trait("Category", "IntegrationClickHouse")]
public sealed class TC05_LiveAuditSinkOutageTests(ITestOutputHelper output)
{
    [TableLoader("saga_verify_tc05_outage")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = true, EmitAuditByDefault = true)]
    public sealed record Tc05OutageAuditEntity : BaseDomain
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
        [SagaMask(ESagaMaskMode.KeepLast4)]
        public string? PhoneNumber { get; set; }

        [Field("secret_pin")]
        [SagaIgnore]
        public string? SecretPin { get; set; }
    }

    [Fact]
    public async Task TC05_AuditSinkOutage_534PartialFailure_FrontRequeue_AndClickHouseRecovery_Live()
    {
        string pgConnStr = LiveTestEndpoints.PostgresVerifyConnStr;
        string chConnStr = LiveTestEndpoints.ClickHouseConnStr;
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(pgConnStr);

        var pg = new PostgresFactoryWrapper(pgConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        var ch = new ClickHouseFactoryWrapper(chConnStr, new ObjectPoolStore(), connectionNumber: 4, isUseCaching: false);
        var unreachablePg = new PostgresFactoryWrapper(
            "Host=127.0.0.1;Port=59997;Username=postgres;Password=password;Database=saga_verify;Timeout=1;",
            new ObjectPoolStore(),
            connectionNumber: 1,
            isUseCaching: false);

        string runActor = $"tc05-outage-{Guid.NewGuid():N}";
        string chTable = $"np_on_db.saga_audit_tc05_{Guid.NewGuid():N}";

        await using (var conn = new NpgsqlConnection(pgConnStr))
        {
            await conn.OpenAsync();
            await using var ddl = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS public.saga_verify_tc05_outage (
                    id UUID PRIMARY KEY,
                    version_id BIGINT NOT NULL DEFAULT 1,
                    balance BIGINT NOT NULL DEFAULT 0,
                    phone_number VARCHAR(32) NULL,
                    secret_pin VARCHAR(32) NULL
                );
                TRUNCATE TABLE public.saga_verify_tc05_outage;
                """, conn);
            await ddl.ExecuteNonQueryAsync();
        }

        await ch.ExecuteAsync($"""
            CREATE TABLE {chTable} (
                saga_id UUID,
                entity_type String,
                key_hash Int64,
                composite_key String,
                operation String,
                from_version Int64,
                to_version Int64,
                changed_fields_json String,
                actor_id String,
                created_at DateTime64(3, 'UTC')
            ) ENGINE = ReplacingMergeTree(to_version)
            ORDER BY (entity_type, key_hash, to_version);
            """, []);

        var ids = Enumerable.Range(0, 5).Select(_ => IndexerMode.CreateGuid()).ToArray();
        using var auditChannel = new SagaAuditChannel(capacity: 256);
        var accessor = new SagaRuntimeAccessor(new SagaRuntimeContext(auditChannel: auditChannel));

        try
        {
            var togFactory = new ToggleFailurePostgresWrapper(unreachablePg, pg) { FailBinaryCopy = true };
            var flushOptions = new SagaAuditFlushOptions
            {
                Enabled = false,
                EnableClickHouseArchival = true,
                ClickHouseFailOpen = false,
                ClickHouseAuditTableName = chTable
            };
            using var auditWorker = new SagaAuditFlushWorker(
                auditChannel,
                [new PostgresSagaAuditSink(togFactory, flushOptions), new ClickHouseSagaAuditSink(ch, flushOptions)],
                flushOptions);

            // 1. Business MERGE + Outbox succeeds (5 Inserted) while audit sink fails BinaryCopy -> 534 & RetryBufferCount == 5
            var inserts = ids.Select((id, i) => new Tc05OutageAuditEntity
            {
                Id = id,
                VersionId = 1,
                Balance = 1000,
                PhoneNumber = $"090123888{i}",
                SecretPin = "9999"
            }).ToList();

            var insCommit = await pg.WithSaga(runActor, accessor).MergeWithDeltaAudit(inserts).CommitOrThrowAsync();
            Assert.Equal(5, insCommit.InsertedCount);

            var outageRes1 = await auditWorker.FlushPendingWithResultAsync();
            Assert.False(outageRes1.Status);
            Assert.Equal(EErrorCode.AuditSinkPartialFailure, outageRes1.ErrorCode);
            Assert.Equal(5, auditWorker.RetryBufferCount);

            // 2. Second MERGE (4 Updated + 1 NoOp) while audit sink is still down -> 534 & front-requeued RetryBufferCount == 9
            var updates = new List<Tc05OutageAuditEntity>(5);
            for (int i = 0; i < 4; i++)
            {
                updates.Add(new Tc05OutageAuditEntity
                {
                    Id = ids[i],
                    VersionId = 1,
                    Balance = 250,
                    PhoneNumber = $"090123999{i}",
                    SecretPin = "0000"
                });
            }
            updates.Add(new Tc05OutageAuditEntity
            {
                Id = ids[4],
                VersionId = 1,
                Balance = 0, // IncrementOnUpdate 0 -> NoOp
                PhoneNumber = "0901238884",
                SecretPin = "9999"
            });

            var updCommit = await pg.WithSaga(runActor, accessor)
                .TrackVersions<Tc05OutageAuditEntity>(updates)
                .MergeWithDeltaAudit(updates)
                .CommitOrThrowAsync();
            Assert.Equal(4, updCommit.UpdatedCount);
            Assert.Equal(1, updCommit.NoOpCount);

            var outageRes2 = await auditWorker.FlushPendingWithResultAsync();
            Assert.False(outageRes2.Status);
            Assert.Equal(EErrorCode.AuditSinkPartialFailure, outageRes2.ErrorCode);
            Assert.Equal(9, auditWorker.RetryBufferCount);
            output.WriteLine($"[TC-05 OUTAGE] AuditSinkPartialFailure(534) surfaced across 2 flush attempts on same SagaAuditFlushWorker; RetryBufferCount={auditWorker.RetryBufferCount}.");

            // 3. Recovery on the EXACT SAME SagaAuditFlushWorker instance -> flush all 9 real buffered records to PG + ClickHouse
            togFactory.FailBinaryCopy = false;
            var recoverRes = await auditWorker.FlushPendingWithResultAsync();
            Assert.True(recoverRes.Status, recoverRes.ErrorMessage);
            Assert.Equal(9, recoverRes.FlushedCount);
            Assert.Equal(0, auditWorker.RetryBufferCount);

            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var qPg = new NpgsqlCommand(
                    "SELECT operation, from_version, to_version, changed_fields_json::text FROM public.saga_entity_audit WHERE actor_id = @actor ORDER BY to_version ASC, composite_key ASC;", conn);
                qPg.Parameters.AddWithValue("actor", runActor);
                await using var reader = await qPg.ExecuteReaderAsync();
                var pgRows = new List<(string Op, long FromV, long ToV, string? Json)>();
                while (await reader.ReadAsync())
                {
                    pgRows.Add((
                        reader.GetString(0),
                        reader.GetInt64(1),
                        reader.GetInt64(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3)));
                }

                Assert.Equal(9, pgRows.Count);
                Assert.All(pgRows.Take(5), r =>
                {
                    Assert.Equal("INSERTED", r.Op);
                    Assert.Equal(0L, r.FromV);
                    Assert.Equal(1L, r.ToV);
                });
                Assert.All(pgRows.Skip(5), r =>
                {
                    Assert.Equal("UPDATED", r.Op);
                    Assert.Equal(1L, r.FromV);
                    Assert.Equal(2L, r.ToV);
                    Assert.NotNull(r.Json);
                    Assert.Contains("balance", r.Json, StringComparison.Ordinal);
                    Assert.Contains("******999", r.Json, StringComparison.Ordinal);
                    Assert.DoesNotContain("secret_pin", r.Json, StringComparison.Ordinal);
                });
            }

            var qCh = await ch.ExecuteAsync(
                $"SELECT to_version, operation, changed_fields_json FROM {chTable} FINAL ORDER BY to_version ASC, composite_key ASC;", []);
            Assert.True(qCh?.Status == true);
            var chTbl = Assert.IsAssignableFrom<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnTableWrapper>(qCh);
            Assert.Equal(9, chTbl.RawData!.Count);
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal(1L, Convert.ToInt64(chTbl.RawData[i][0]));
                Assert.Equal("INSERTED", chTbl.RawData[i][1]?.ToString());
            }
            for (int i = 5; i < 9; i++)
            {
                Assert.Equal(2L, Convert.ToInt64(chTbl.RawData[i][0]));
                Assert.Equal("UPDATED", chTbl.RawData[i][1]?.ToString());
                Assert.Contains("******999", chTbl.RawData[i][2]?.ToString() ?? string.Empty, StringComparison.Ordinal);
            }

            output.WriteLine("[TC-05 RECOVERY] Same SagaAuditFlushWorker flushed 9/9 real buffered MergeWithDeltaAudit records to PG BinaryCopy + ClickHouse in chronological order (RetryBufferCount=0).");
        }
        finally
        {
            await ch.ExecuteAsync($"DROP TABLE IF EXISTS {chTable};", []);
            await using var conn = new NpgsqlConnection(pgConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.saga_outbox WHERE entity_type = 'saga_verify_tc05_outage';
                DELETE FROM public.saga_entity_audit WHERE actor_id = @actor;
                DROP TABLE IF EXISTS public.saga_verify_tc05_outage;
                """, conn);
            cleanup.Parameters.AddWithValue("actor", runActor);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class ToggleFailurePostgresWrapper(
        IPostgresFactoryWrapper failing,
        IPostgresFactoryWrapper healthy) : IPostgresFactoryWrapper
    {
        public bool FailBinaryCopy { get; set; }
        private IPostgresFactoryWrapper Active => FailBinaryCopy ? failing : healthy;

        public string? FactoryOptionCode => Active.FactoryOptionCode;
        public Common.Extensions.NpOn.CommonEnums.DatabaseEnums.EDb GetDbType() => Active.GetDbType();
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> BinaryCopy(
            string tableName,
            IReadOnlyList<string> columns,
            IReadOnlyList<object?[]> rows,
            IReadOnlyList<NpgsqlTypes.NpgsqlDbType>? columnTypes = null,
            CancellationToken cancellationToken = default)
            => Active.BinaryCopy(tableName, columns, rows, columnTypes, cancellationToken);

        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.Add(domains, isUseDefaultWhenNull);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.Update(domains, isUseDefaultWhenNull);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.Merge(domains, isUseDefaultWhenNull);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => Active.Delete(domains);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> Execute(Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbExecuteCommand npOnExecuteCommand) => Active.Execute(npOnExecuteCommand);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> BulkCopy(Common.Extensions.NpOn.ICommonDb.DbResults.INpOnTableWrapper table, string tableName) => Active.BulkCopy(table, tableName);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.BulkCopy(domains, isUseDefaultWhenNull);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.BulkMerge(domains, isUseDefaultWhenNull);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> ExecuteAsync(Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand dbCommand) => Active.ExecuteAsync(dbCommand);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> ExecuteAsync(string queryString, List<Common.Extensions.NpOn.ICommonDb.DbCommands.INpOnDbCommandParam> parameters) => Active.ExecuteAsync(queryString, parameters);
        public Task<List<T>> QueryAsync<T>(Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand dbCommand) where T : class => Active.QueryAsync<T>(dbCommand);
        public Task<List<T>> QueryAsync<T>(string queryString, List<Common.Extensions.NpOn.ICommonDb.DbCommands.INpOnDbCommandParam>? parameters = null) where T : class => Active.QueryAsync<T>(queryString, parameters);
        public Task<Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<Common.Extensions.NpOn.ICommonDb.DbCommands.INpOnDbCommandParam>? parameters) => Active.ExecuteFuncParams(funcName, parameters);
        public Task<Dictionary<Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand, Common.Extensions.NpOn.ICommonDb.DbResults.INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand> commands) => Active.ExecuteWithTransaction(commands);
        public Common.Extensions.NpOn.ICommonDb.DbCommands.IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => Active.CommandBuilder(domains, actionType, isUseDefaultWhenNull);
    }
}
