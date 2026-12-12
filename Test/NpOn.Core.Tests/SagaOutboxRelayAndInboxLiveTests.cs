using System.Net.Sockets;
using System.Text;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.AccountService.RabbitMqConsumers;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using NpOn.Core.Tests.Infrastructure;
using RabbitMQ.Client;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

[Collection("PostgresAndRabbitMqSagaSerial")]
public sealed class SagaOutboxRelayAndInboxLiveTests(ITestOutputHelper output)
{
    private static string PostgresConnStr => LiveTestEndpoints.PostgresVerifyConnStr;
    private static string PostgresAccountConnStr => LiveTestEndpoints.PostgresAccountConnStr;

    private const string TestJwtSecret =
        "NpOn-M2-Live-Verification-Jwt-Key-Must-Exceed-512-Bits-For-HS512-Signing-2026-Key!";

    [TableLoader("saga_m2_merge_test")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = true, EmitAuditByDefault = true)]
    [SagaOutbox("m2.merge")]
    public sealed record M2MergeAuditEntity : BaseDomain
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

    private static Task EnsureSagaSchemaAsync(string? connStr = null) =>
        LiveTestEndpoints.EnsurePostgresV001SchemaAsync(connStr ?? PostgresConnStr);

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task TC02_PostgresSagaInboxStore_Idempotency_CollisionGuard_DlqAndReplay()
    {
        await EnsureSagaSchemaAsync();
        string runId = $"M2_TC02_{Guid.NewGuid():N}";
        string entityType = runId;
        string entityKey = $"WALLET#{runId}";
        long keyHash = SagaKeyHasher.Hash64(entityKey.AsSpan());
        long appliedBalance = 0;

        var factory = new PostgresFactoryWrapper(PostgresConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        var inbox = new PostgresSagaInboxStore(factory, new SagaInboxOptions { MaxRetryBeforeDeadLetter = 3 });

        try
        {
            // 1. Genesis v=0 -> v=1 Applied
            var r1 = await inbox.ProcessAsync(
                new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m1", 0, 1, "{\"delta\":500}"),
                _ => { appliedBalance += 500; return Task.CompletedTask; });
            Assert.Equal(ESagaInboxProcessingResult.Applied, r1.Result);
            Assert.Equal(1L, r1.CurrentAppliedVersion);
            Assert.Equal(500L, appliedBalance);

            // 2. Duplicate v=0 -> v=1 DuplicateDropped
            var dup = await inbox.ProcessAsync(
                new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m1-dup", 0, 1, "{\"delta\":500}"),
                _ => { appliedBalance += 500; return Task.CompletedTask; });
            Assert.Equal(ESagaInboxProcessingResult.DuplicateDropped, dup.Result);
            Assert.Equal(500L, appliedBalance);

            // 3. Stale base branch pre=0, post=2 vs applied=1 -> ConflictRejected (409)
            var stale = await inbox.ProcessAsync(
                new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m-stale", 0, 2, "{\"delta\":100}"));
            Assert.Equal(ESagaInboxProcessingResult.ConflictRejected, stale.Result);
            Assert.Equal(EErrorCode.ConcurrencyConflict, stale.ErrorCode);

            // 4. Synthetic 64-bit key_hash collision (same entity_type + same key_hash row in DB, different composite_key)
            // Update composite_key temporarily or insert another key that collides via direct DB seed
            string collidingType = $"{runId}_COLL";
            string storedKey = $"STORED_KEY_{runId}";
            string incomingOtherKey = $"DIFFERENT_KEY_{runId}";
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var seed = new NpgsqlCommand("""
                    INSERT INTO public.saga_inbox_entity_state
                        (entity_type, key_hash, composite_key, last_applied_version, last_message_id, is_quarantined, retry_count)
                    VALUES (@et, @kh, @ck, 1, 'seed', FALSE, 0);
                    """, conn);
                seed.Parameters.AddWithValue("et", collidingType);
                seed.Parameters.AddWithValue("kh", SagaKeyHasher.Hash64(incomingOtherKey.AsSpan()));
                seed.Parameters.AddWithValue("ck", storedKey);
                await seed.ExecuteNonQueryAsync();
            }

            var collision = await inbox.ProcessAsync(
                new SagaInboxEnvelope(collidingType, incomingOtherKey, $"{runId}-coll", 1, 2, "{}"));
            Assert.Equal(ESagaInboxProcessingResult.ConflictRejected, collision.Result);
            Assert.Equal(EErrorCode.ConcurrencyConflict, collision.ErrorCode);

            // 5. Out-of-order v=5 (pre=4) deferred twice, then quarantined on 3rd attempt (535)
            var g1 = await inbox.ProcessAsync(new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m5", 4, 5, "{\"delta\":400}"));
            Assert.Equal(ESagaInboxProcessingResult.DeferredOutOfOrder, g1.Result);

            var g2 = await inbox.ProcessAsync(new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m5", 4, 5, "{\"delta\":400}"));
            Assert.Equal(ESagaInboxProcessingResult.DeferredOutOfOrder, g2.Result);

            var g3 = await inbox.ProcessAsync(new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m5", 4, 5, "{\"delta\":400}"));
            Assert.Equal(ESagaInboxProcessingResult.DeadLetter, g3.Result);
            Assert.Equal(EErrorCode.InboxCausalityGapDeadLetter, g3.ErrorCode);
            Assert.NotNull(g3.DlqId);

            // 6. Gap fill v=2..4 with allowQuarantinedGapFill=true
            for (long v = 1; v < 4; v++)
            {
                var fill = await inbox.ProcessAsync(
                    new SagaInboxEnvelope(entityType, entityKey, $"{runId}-m{v + 1}", v, v + 1, "{\"delta\":200}"),
                    _ => { appliedBalance += 200; return Task.CompletedTask; },
                    allowQuarantinedGapFill: true);
                Assert.Equal(ESagaInboxProcessingResult.Applied, fill.Result);
            }

            // 7. ReplayDeadLetterAsync -> applies v=5, un-quarantines entity, marks DLQ RESOLVED
            var replay = await inbox.ReplayDeadLetterAsync(
                g3.DlqId!.Value,
                (payload, _) => { appliedBalance += 400; return Task.CompletedTask; });
            Assert.Equal(ESagaInboxProcessingResult.Applied, replay.Result);
            Assert.Equal(5L, replay.CurrentAppliedVersion);
            Assert.Equal(1500L, appliedBalance);

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var checkState = new NpgsqlCommand(
                    "SELECT last_applied_version, is_quarantined FROM public.saga_inbox_entity_state WHERE entity_type = @et AND key_hash = @kh;",
                    conn);
                checkState.Parameters.AddWithValue("et", entityType);
                checkState.Parameters.AddWithValue("kh", keyHash);
                await using var r = await checkState.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal(5L, r.GetInt64(0));
                Assert.False(r.GetBoolean(1));
                await r.CloseAsync();

                await using var checkDlq = new NpgsqlCommand(
                    "SELECT status, resolved_at IS NOT NULL FROM public.saga_inbox_dead_letter WHERE dlq_id = @id;", conn);
                checkDlq.Parameters.AddWithValue("id", g3.DlqId.Value);
                await using var dr = await checkDlq.ExecuteReaderAsync();
                Assert.True(await dr.ReadAsync());
                Assert.Equal("RESOLVED", dr.GetString(0));
                Assert.True(dr.GetBoolean(1));
            }
        }
        finally
        {
            await using var conn = new NpgsqlConnection(PostgresConnStr);
            await conn.OpenAsync();
            await using var delCmd = new NpgsqlCommand("""
                DELETE FROM public.saga_inbox_dead_letter WHERE entity_type LIKE @pat;
                DELETE FROM public.saga_inbox_entity_state WHERE entity_type LIKE @pat;
                """, conn);
            delCmd.Parameters.AddWithValue("pat", $"{runId}%");
            await delCmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    [Trait("Category", "IntegrationRabbitMqVerify")]
    public async Task TC04_OutboxRelayWorker_StaleRecovery_HeadOfLineCausalOrder_PendingDlq_AndBasicReturn()
    {
        await EnsureSagaSchemaAsync();
        string runId = $"M2_TC04_{Guid.NewGuid():N}";
        string entityType = runId;
        var factory = new PostgresFactoryWrapper(PostgresConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);

        long staleId, causalV1Id, causalV2Id, poisonId;

        try
        {
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();

                // 1. Stale PROCESSING row (>120s)
                await using (var cmd = new NpgsqlCommand("""
                    INSERT INTO public.saga_outbox
                        (saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status, updated_at)
                    VALUES
                        (@sid, @et, @kh, @ek, 0, 1, 1, 'StaleEvt', '{"k":"stale"}'::jsonb, 'PROCESSING', CURRENT_TIMESTAMP - INTERVAL '5 minutes')
                    RETURNING outbox_id;
                    """, conn))
                {
                    cmd.Parameters.AddWithValue("sid", IndexerMode.CreateSagaId());
                    cmd.Parameters.AddWithValue("et", entityType);
                    cmd.Parameters.AddWithValue("kh", SagaKeyHasher.Hash64($"{runId}:stale".AsSpan()));
                    cmd.Parameters.AddWithValue("ek", $"{runId}:stale");
                    staleId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
                }

                // 2. Causal pair sharing (entity_type, key_hash)
                string causalKey = $"{runId}:causal";
                long causalHash = SagaKeyHasher.Hash64(causalKey.AsSpan());
                await using (var cmd = new NpgsqlCommand("""
                    INSERT INTO public.saga_outbox
                        (saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status)
                    VALUES
                        (@sid1, @et, @kh, @ek, 0, 1, 1, 'CausalV1', '{"v":1}'::jsonb, 'NEW')
                    RETURNING outbox_id;
                    """, conn))
                {
                    cmd.Parameters.AddWithValue("sid1", IndexerMode.CreateSagaId());
                    cmd.Parameters.AddWithValue("et", entityType);
                    cmd.Parameters.AddWithValue("kh", causalHash);
                    cmd.Parameters.AddWithValue("ek", causalKey);
                    causalV1Id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
                }

                await using (var cmd = new NpgsqlCommand("""
                    INSERT INTO public.saga_outbox
                        (saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status)
                    VALUES
                        (@sid2, @et, @kh, @ek, 1, 2, 2, 'CausalV2', '{"v":2}'::jsonb, 'NEW')
                    RETURNING outbox_id;
                    """, conn))
                {
                    cmd.Parameters.AddWithValue("sid2", IndexerMode.CreateSagaId());
                    cmd.Parameters.AddWithValue("et", entityType);
                    cmd.Parameters.AddWithValue("kh", causalHash);
                    cmd.Parameters.AddWithValue("ek", causalKey);
                    causalV2Id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
                }

                // 3. Poison row (will fail 5 times -> PENDING_DLQ on broker drop -> DEAD_LETTER on DLQ recovery)
                string poisonKey = $"{runId}:poison";
                await using (var cmd = new NpgsqlCommand("""
                    INSERT INTO public.saga_outbox
                        (saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status)
                    VALUES
                        (@sidp, @et, @kh, @ek, 0, 1, 1, 'PoisonEvt', '{"poison":true}'::jsonb, 'NEW')
                    RETURNING outbox_id;
                    """, conn))
                {
                    cmd.Parameters.AddWithValue("sidp", IndexerMode.CreateSagaId());
                    cmd.Parameters.AddWithValue("et", entityType);
                    cmd.Parameters.AddWithValue("kh", SagaKeyHasher.Hash64(poisonKey.AsSpan()));
                    cmd.Parameters.AddWithValue("ek", poisonKey);
                    poisonId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
                }
            }

            var publishedSequence = new List<long>();
            bool failCausalV1Once = true;
            bool allowDlqPublish = false;

            using var relay = new SagaOutboxRelayWorker(
                new PostgresSagaOutboxStore(factory),
                transport: null,
                new SagaOutboxRelayOptions
                {
                    BatchSize = 50,
                    MaxRetryCount = 5,
                    StaleProcessingRecoverySeconds = 120
                },
                NullLogger<SagaOutboxRelayWorker>.Instance,
                publishOverride: (rec, _) =>
                {
                    if (rec.OutboxId == poisonId)
                        throw new InvalidOperationException("Simulated poison failure");

                    if (rec.OutboxId == causalV1Id && failCausalV1Once)
                    {
                        failCausalV1Once = false;
                        throw new InvalidOperationException("Simulated transient v1 failure");
                    }

                    publishedSequence.Add(rec.OutboxId);
                    return Task.CompletedTask;
                },
                dlqPublishOverride: (_, _) => Task.FromResult(allowDlqPublish));

            // Recover stale >120s claim -> NEW + retry_count=1 + error_code=531
            int recovered = await relay.RecoverStaleClaimsAsync();
            Assert.Equal(1, recovered);

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var q = new NpgsqlCommand("SELECT status, retry_count, error_code FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                q.Parameters.AddWithValue("id", staleId);
                await using var r = await q.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal("NEW", r.GetString(0));
                Assert.Equal(1, r.GetInt32(1));
                Assert.Equal(531, r.GetInt32(2));
            }

            // Poll 1: staleId publishes, causalV1 fails (536, retry=1) blocking causalV2 (stays NEW!), poison fails (536, retry=1)
            await relay.ProcessBatchAsync();
            Assert.Contains(staleId, publishedSequence);
            Assert.DoesNotContain(causalV2Id, publishedSequence);

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var q = new NpgsqlCommand("SELECT status, retry_count, error_code FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                q.Parameters.AddWithValue("id", causalV2Id);
                await using var r = await q.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal("NEW", r.GetString(0)); // Blocked by v1 head-of-line causality!
                await r.CloseAsync();

                await using var qp = new NpgsqlCommand("SELECT status, retry_count, error_code FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                qp.Parameters.AddWithValue("id", poisonId);
                await using var rp = await qp.ExecuteReaderAsync();
                Assert.True(await rp.ReadAsync());
                Assert.Equal("FAILED", rp.GetString(0));
                Assert.Equal(1, rp.GetInt32(1));
                Assert.Equal(536, rp.GetInt32(2));
            }

            // Poll 2: causalV1 succeeds, causalV2 still waits until next poll (since NOT EXISTS was evaluated at claim time)
            await relay.ProcessBatchAsync();
            // Poll 3: causalV2 succeeds strictly AFTER causalV1
            await relay.ProcessBatchAsync();
            int v1Pos = publishedSequence.IndexOf(causalV1Id);
            int v2Pos = publishedSequence.IndexOf(causalV2Id);
            Assert.True(v1Pos >= 0 && v2Pos > v1Pos, "Causal v1 MUST publish strictly before v2.");

            // Poll 4 & 5: poison hits MaxRetryCount=5 while DLQ publish drops -> PENDING_DLQ (516)
            await relay.ProcessBatchAsync(); // retry 4 -> FAILED (536)
            await relay.ProcessBatchAsync(); // retry 5 -> PENDING_DLQ (516)

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var qp = new NpgsqlCommand("SELECT status, retry_count, error_code FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                qp.Parameters.AddWithValue("id", poisonId);
                await using var rp = await qp.ExecuteReaderAsync();
                Assert.True(await rp.ReadAsync());
                Assert.Equal("PENDING_DLQ", rp.GetString(0));
                Assert.Equal(5, rp.GetInt32(1));
                Assert.Equal(516, rp.GetInt32(2));
            }

            // Restore DLQ publish -> next poll drains PENDING_DLQ -> DEAD_LETTER (532)
            allowDlqPublish = true;
            await relay.ProcessBatchAsync();

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var qp = new NpgsqlCommand("SELECT status, error_code, processed_at IS NOT NULL FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                qp.Parameters.AddWithValue("id", poisonId);
                await using var rp = await qp.ExecuteReaderAsync();
                Assert.True(await rp.ReadAsync());
                Assert.Equal("DEAD_LETTER", rp.GetString(0));
                Assert.Equal(532, rp.GetInt32(1));
                Assert.True(rp.GetBoolean(2));
            }

            // Live RabbitMQ mandatory: true + Basic.Return verification against npon_verify_rabbitmq (25672)
            string rmqConnStr = LiveTestEndpoints.RabbitMqVerifyConnStr;
            {
                string unroutableEx = $"m2.unroutable.{Guid.NewGuid():N}";
                string dlxEx = $"m2.dlx.{Guid.NewGuid():N}";
                string dlqName = $"m2.dlq.{Guid.NewGuid():N}";

                await using var rmqConn = new RabbitMqConnection(rmqConnStr, unroutableEx);
                Assert.True(await rmqConn.EnsureConnectedAsync());

                long unroutableId;
                await using (var conn = new NpgsqlConnection(PostgresConnStr))
                {
                    await conn.OpenAsync();
                    await using var cmd = new NpgsqlCommand("""
                        INSERT INTO public.saga_outbox
                            (saga_id, entity_type, key_hash, entity_key, pre_version, post_version, sequence_number, event_type, payload_json, status)
                        VALUES
                            (@sid, @et, @kh, 'no-bound-queue-routing-key', 0, 1, 1, 'UnroutableEvt', '{"x":1}'::jsonb, 'NEW')
                        RETURNING outbox_id;
                        """, conn);
                    cmd.Parameters.AddWithValue("sid", IndexerMode.CreateSagaId());
                    cmd.Parameters.AddWithValue("et", entityType);
                    cmd.Parameters.AddWithValue("kh", SagaKeyHasher.Hash64("no-bound-queue-routing-key".AsSpan()));
                    unroutableId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
                }

                using var transport = new RabbitMqSagaOutboxTransport(rmqConn);
                using var liveRelay = new SagaOutboxRelayWorker(
                    new PostgresSagaOutboxStore(factory),
                    transport,
                    new SagaOutboxRelayOptions
                    {
                        ExchangeName = unroutableEx,
                        DeadLetterExchangeName = dlxEx,
                        DeadLetterQueueName = dlqName,
                        DeadLetterRoutingKey = dlqName,
                        MaxRetryCount = 2
                    });

                int count = await liveRelay.ProcessBatchAsync();
                Assert.Equal(0, count); // Basic.Return must reject unroutable mandatory message!

                await using (var conn = new NpgsqlConnection(PostgresConnStr))
                {
                    await conn.OpenAsync();
                    await using var q = new NpgsqlCommand("SELECT status, error_code, last_error FROM public.saga_outbox WHERE outbox_id = @id;", conn);
                    q.Parameters.AddWithValue("id", unroutableId);
                    await using var r = await q.ExecuteReaderAsync();
                    Assert.True(await r.ReadAsync());
                    Assert.Equal("FAILED", r.GetString(0));
                    Assert.Equal(536, r.GetInt32(1));
                    Assert.Contains("Basic.Return", r.GetString(2), StringComparison.OrdinalIgnoreCase);
                }

                var cleanupCh = await rmqConn.RentPublishChannelAsync();
                try
                {
                    await cleanupCh.ExchangeDeleteAsync(unroutableEx);
                    await cleanupCh.QueueDeleteAsync(dlqName);
                    await cleanupCh.ExchangeDeleteAsync(dlxEx);
                }
                finally
                {
                    await rmqConn.ReturnPublishChannelAsync(cleanupCh);
                }
            }
        }
        finally
        {
            await using var conn = new NpgsqlConnection(PostgresConnStr);
            await conn.OpenAsync();
            await using var del = new NpgsqlCommand("DELETE FROM public.saga_outbox WHERE entity_type = @et;", conn);
            del.Parameters.AddWithValue("et", entityType);
            await del.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task TC05_MergeReturningDeltaAudit_NoOpSuppression_OccRollback_AndBinaryCopyFlush()
    {
        await EnsureSagaSchemaAsync();
        var factory = new PostgresFactoryWrapper(PostgresConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        using var auditChannel = new SagaAuditChannel(1000);
        var accessor = new SagaRuntimeAccessor(new SagaRuntimeContext(auditChannel: auditChannel));

        await using (var conn = new NpgsqlConnection(PostgresConnStr))
        {
            await conn.OpenAsync();
            await using var ddl = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS public.saga_m2_merge_test (
                    id UUID PRIMARY KEY,
                    version_id BIGINT NOT NULL DEFAULT 1,
                    balance BIGINT NOT NULL DEFAULT 0,
                    nickname VARCHAR(128) NULL,
                    tier VARCHAR(64) NOT NULL DEFAULT 'FREE',
                    phone_number VARCHAR(32) NULL,
                    secret_note TEXT NULL
                );
                TRUNCATE TABLE public.saga_m2_merge_test;
                """, conn);
            await ddl.ExecuteNonQueryAsync();
        }

        var insertedIds = Enumerable.Range(0, 5).Select(_ => IndexerMode.CreateGuid()).ToArray();
        string runActor = $"m2-actor-{Guid.NewGuid():N}";

        try
        {
            // 1. Insert 5 records
            var initialBatch = insertedIds.Select((id, i) => new M2MergeAuditEntity
            {
                Id = id,
                VersionId = 1,
                Balance = 1000,
                Nickname = $"User{i}",
                Tier = "GOLD",
                PhoneNumber = "0901238880",
                SecretNote = "top-secret-1"
            }).ToList();

            var insertCommit = await factory.WithSaga(runActor, accessor)
                .MergeWithDeltaAudit(initialBatch)
                .CommitOrThrowAsync();

            Assert.True(insertCommit.Succeeded);
            Assert.Equal(5, insertCommit.InsertedCount);
            Assert.Equal(5, insertCommit.OutboxInsertedCount);

            // 2. Update 4 records + 1 true NoOp (id[4] has balance=0 increment, nickname=null PreserveExisting, tier changed Immutable, phone & secret_note unchanged)
            var updateBatch = new List<M2MergeAuditEntity>(5);
            for (int i = 0; i < 4; i++)
            {
                updateBatch.Add(new M2MergeAuditEntity
                {
                    Id = insertedIds[i],
                    VersionId = 1,
                    Balance = 250, // IncrementOnUpdate -> 1000 + 250 = 1250
                    Nickname = null, // PreserveExistingWhenNull -> keeps User{i}
                    Tier = "PLATINUM_IGNORED", // ImmutableOnUpdate -> stays GOLD
                    PhoneNumber = "0901239999", // KeepLast4 -> ******8880 -> ******9999
                    SecretNote = "top-secret-2"
                });
            }

            updateBatch.Add(new M2MergeAuditEntity
            {
                Id = insertedIds[4],
                VersionId = 1,
                Balance = 0, // IncrementOnUpdate by 0 -> NoOp
                Nickname = null, // PreserveExistingWhenNull -> NoOp
                Tier = "PLATINUM_IGNORED", // ImmutableOnUpdate -> NoOp
                PhoneNumber = "0901238880", // Identical -> NoOp
                SecretNote = "top-secret-1" // Identical -> NoOp
            });

            var updateCommit = await factory.WithSaga(runActor, accessor)
                .TrackVersions<M2MergeAuditEntity>(updateBatch)
                .MergeWithDeltaAudit(updateBatch)
                .CommitOrThrowAsync();

            Assert.Equal(4, updateCommit.UpdatedCount);
            Assert.Equal(1, updateCommit.NoOpCount);
            Assert.Equal(4, updateCommit.OutboxInsertedCount); // NoOp skipped outbox!

            var u0 = Assert.Single(updateCommit.MergeOutcomes, o => o.EntityKey == insertedIds[0].ToString("D"));
            Assert.Equal(EMergeClassification.Updated, u0.Classification);
            Assert.Equal(1L, u0.FromVersion);
            Assert.Equal(2L, u0.ToVersion);
            Assert.Contains(u0.Deltas, d => d.ColumnName == "balance" && Convert.ToInt64(d.OldValue) == 1000L && Convert.ToInt64(d.NewValue) == 1250L);
            Assert.Contains(u0.Deltas, d => d.ColumnName == "phone_number" && (string?)d.OldValue == "******8880" && (string?)d.NewValue == "******9999");
            Assert.DoesNotContain(u0.Deltas, d => d.ColumnName == "secret_note");
            Assert.DoesNotContain(u0.Deltas, d => d.ColumnName == "tier");

            // 3. Verify OCC conflict on stale version_id=1 (now 2 in DB) rolls back cleanly with 0 leaked outbox rows
            int outboxBeforeConflict;
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var cnt = new NpgsqlCommand("SELECT COUNT(*) FROM public.saga_outbox WHERE entity_type = 'saga_m2_merge_test';", conn);
                outboxBeforeConflict = Convert.ToInt32(await cnt.ExecuteScalarAsync());
            }

            var staleEntity = updateBatch[0] with { VersionId = 1 }; // DB is at 2
            await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
                factory.WithSaga(runActor, accessor)
                    .TrackVersion<M2MergeAuditEntity>(staleEntity.Id, 1)
                    .MergeWithDeltaAudit([staleEntity])
                    .CommitOrThrowAsync());

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var cnt = new NpgsqlCommand("SELECT COUNT(*) FROM public.saga_outbox WHERE entity_type = 'saga_m2_merge_test';", conn);
                int outboxAfterConflict = Convert.ToInt32(await cnt.ExecuteScalarAsync());
                Assert.Equal(outboxBeforeConflict, outboxAfterConflict);

                // Verify NoOp entity[4] remained at version_id=1 and tier remained 'GOLD'
                await using var q4 = new NpgsqlCommand("SELECT version_id, tier FROM public.saga_m2_merge_test WHERE id = @id;", conn);
                q4.Parameters.AddWithValue("id", insertedIds[4]);
                await using var r4 = await q4.ExecuteReaderAsync();
                Assert.True(await r4.ReadAsync());
                Assert.Equal(1L, r4.GetInt64(0));
                Assert.Equal("GOLD", r4.GetString(1));
            }

            // 4. Flush 9 audit records via NpgsqlBinaryImporter (JSONB)
            using var flushWorker = new SagaAuditFlushWorker(auditChannel, [new PostgresSagaAuditSink(factory)]);
            var flushRes = await flushWorker.FlushPendingWithResultAsync();
            Assert.True(flushRes.Status);
            Assert.Equal(9, flushRes.FlushedCount);

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var qAudit = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_entity_audit WHERE actor_id = @actor AND entity_type = 'saga_m2_merge_test';", conn);
                qAudit.Parameters.AddWithValue("actor", runActor);
                Assert.Equal(9, Convert.ToInt32(await qAudit.ExecuteScalarAsync()));
            }
        }
        finally
        {
            await using var conn = new NpgsqlConnection(PostgresConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.saga_outbox WHERE entity_type = 'saga_m2_merge_test';
                DELETE FROM public.saga_entity_audit WHERE actor_id = @actor;
                DROP TABLE IF EXISTS public.saga_m2_merge_test;
                """, conn);
            cleanup.Parameters.AddWithValue("actor", runActor);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class StubAuthStorageAdapter : IAuthenticationStorageAdapter
    {
        public AccountRModel? StoredAccount { get; set; }
        public AccountLoginRModel? StoredLogin { get; set; }

        public Task<List<AccountRModel>?> AccountGetByNumberPhoneOrEmailOrUsername(string phoneNumber, string email, string username) =>
            Task.FromResult<List<AccountRModel>?>(StoredAccount != null ? [StoredAccount] : []);

        public Task<AccountRModel?> AccountGetByUsernameAndPassword(string username, string password) =>
            Task.FromResult(StoredAccount);

        public Task<List<AccountLoginRModel>?> AccountLoginInfoGetByRefreshToken(string refreshToken) =>
            Task.FromResult<List<AccountLoginRModel>?>(StoredLogin != null ? [StoredLogin] : []);

        public Task<AccountRModel?> AccountGetById(string accountId) =>
            Task.FromResult(StoredAccount);

        public Task<List<AccountRModel>?> AccountGetByIds(string[]? accountIds) =>
            Task.FromResult<List<AccountRModel>?>(StoredAccount != null ? [StoredAccount] : []);

        public Task<AccountLoginRModel?> AccountLoginInfoGetBySessionId(string sessionId) =>
            Task.FromResult(StoredLogin);
    }

    private sealed class NoOpPermService : IAccountPermissionInternalService
    {
        public Task<CommonResponse<AccountPermissionExceptionRModel[]?>> AccountPermissionExceptionQuickGetByAccountId(
            AccountPermissionExceptionGetByAccountIdQuery exceptionGetByAccountIdQuery) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> SyncPermissionWithController(AccountPermissionControllerAddOrChangeCommand[] command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ClearOldControllersVersion(AccountPermissionControllerDeleteByHostCodeAndVersionIdCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> AddOrChangeAccountPermissionException(AccountPermissionExceptionAddOrChangeCommand[] commands) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> AddOrChangeManyAccountPermissionException(AccountPermissionExceptionAddOrChangeManyCommand command) => throw new NotImplementedException();

        public Task<CommonResponse<AccountPermissionExceptionCacheState?>> HealAndRefreshPermissionState(string accountId)
        {
            var r = new CommonResponse<AccountPermissionExceptionCacheState?>();
            r.SetSuccess();
            return Task.FromResult(r);
        }

        public Task<CommonResponse<AccountPermissionControllerRModel?>> GetPermissionControllerByCode(string controllerCode) => throw new NotImplementedException();
    }

    private sealed class NoOpAuthRedisRepo : IAccountTokenAndPermissionRedisRepository
    {
        public Task<bool> AddCachingPermissionException(string accountId, AccountPermissionExceptionRModel[]? accountPermissions) => Task.FromResult(true);
        public Task<string[]?> GetCachingPermissionException(string accountId) => Task.FromResult<string[]?>(null);
        public Task<bool> SetAccountPermissionState(string accountId, AccountPermissionExceptionCacheState state) => Task.FromResult(true);
        public Task<AccountPermissionExceptionCacheState?> GetAccountPermissionState(string accountId) => Task.FromResult<AccountPermissionExceptionCacheState?>(null);
        public Task<long> GetPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<long> BumpPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountId(string accountId) => Task.FromResult(true);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountIds(string[] accountIds) => Task.FromResult(true);
    }

    private sealed class NoOpZmqFactory : IZeroMqTwoWayFactory
    {
        public Task<IZeroMqTwoWayProvider> CreateClientAsync(EUrlConfiguration urlConfig) => throw new NotImplementedException();
        public IZeroMqTwoWayProvider? TryGet(EUrlConfiguration urlConfiguration) => null;
        public Task<bool> TrySendTo<TRequest>(IEnumerable<EUrlConfiguration>? configurations, TRequest request) => Task.FromResult(true);
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task AccountServicePilot_SignupOutbox_SurvivesOfflineBroker_AndInboxAppliesIdempotently()
    {
        await EnsureSagaSchemaAsync(PostgresAccountConnStr);

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtTokensKey"] = TestJwtSecret,
                ["LoginTokenExpiresTime"] = "60",
                ["RefreshTokenExpiredTime"] = "1440",
            })
            .Build();
        cfg.InitConfigs(typeof(EApplicationConfiguration));

        var factory = new PostgresFactoryWrapper(PostgresAccountConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        var storage = new StubAuthStorageAdapter();
        var authService = new AuthenticationService(
            factory,
            storage,
            new NoOpZmqFactory(),
            new NoOpPermService(),
            new NoOpAuthRedisRepo(),
            rabbitMqProducer: null, // Explicitly null: Outbox MUST persist without RabbitMQ!
            NullLogger<CommonService>.Instance);

        string uniqueUser = $"m2pilot_{Guid.NewGuid():N}";
        Guid? createdAccountId = null;
        string? createdSessionId = null;

        try
        {
            // Clean any unrelated leftover pending rows before running relay
            await using (var conn = new NpgsqlConnection(PostgresAccountConnStr))
            {
                await conn.OpenAsync();
                await using var cleanupPre = new NpgsqlCommand(
                    "UPDATE public.saga_outbox SET status = 'PUBLISHED' WHERE status IN ('NEW', 'PROCESSING', 'FAILED', 'PENDING_DLQ') AND entity_type = 'acc_srv_account_login';",
                    conn);
                await cleanupPre.ExecuteNonQueryAsync();
            }

            // 1. Signup persists acc_srv_account + saga_outbox atomically (with RabbitMQ offline/absent)
            var signupResp = await authService.Signup(new AccountSignupCommand
            {
                UserName = uniqueUser,
                Password = "Password123!",
                FullName = "M2 Pilot",
                PhoneNumber = "0909876543",
                Email = $"{uniqueUser}@example.com",
                ClientId = "m2-test-client",
                AuthType = EAuthentication.WebApp
            });

            Assert.True(signupResp.Status, signupResp.Message);
            Assert.NotNull(signupResp.Data);
            createdAccountId = signupResp.Data!.AccountId;
            createdSessionId = signupResp.Data.SessionId;
            Assert.NotEqual(Guid.Empty, createdAccountId.Value);
            Assert.Equal(7, createdAccountId.Value.Version);

            // Verify outbox row exists in PostgreSQL
            await using (var conn = new NpgsqlConnection(PostgresAccountConnStr))
            {
                await conn.OpenAsync();
                await using var q = new NpgsqlCommand(
                    "SELECT status, event_type, pre_version, post_version FROM public.saga_outbox WHERE entity_type = 'acc_srv_account_login' AND entity_key = @ek;",
                    conn);
                q.Parameters.AddWithValue("ek", createdSessionId);
                await using var r = await q.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal("NEW", r.GetString(0));
                Assert.Equal(nameof(AccountSaveLoginEvent), r.GetString(1));
                Assert.Equal(0L, r.GetInt64(2));
                Assert.Equal(1L, r.GetInt64(3));
            }

            // 2. Drain outbox via SagaOutboxRelayWorker into IPostgresSagaInboxStore + SaveLogin
            var inboxStore = new PostgresSagaInboxStore(factory, new SagaInboxOptions { MaxRetryBeforeDeadLetter = 3 });
            var decorator = new SagaInboxConsumerDecorator<AccountSaveLoginEvent>(
                inboxStore,
                (evt, delivery) => new SagaInboxEnvelope(
                    "acc_srv_account_login",
                    evt.SessionId,
                    delivery?.MessageId ?? evt.SessionId,
                    0,
                    1,
                    JsonMode.ToJson(evt)));

            using var relay = new SagaOutboxRelayWorker(
                new PostgresSagaOutboxStore(factory),
                transport: null,
                new SagaOutboxRelayOptions { BatchSize = 20 },
                NullLogger<SagaOutboxRelayWorker>.Instance,
                publishOverride: async (rec, ct) =>
                {
                    if (rec.EntityKey != createdSessionId)
                        return;

                    var evt = JsonMode.FromJson<AccountSaveLoginEvent>(rec.PayloadJson)!;
                    var firstOutcome = await decorator.HandleAsync(evt, async (e, _) =>
                    {
                        var r = await authService.SaveLogin(e);
                        Assert.True(r.Status, r.Message);
                    }, cancellationToken: ct);
                    Assert.Equal(ESagaInboxProcessingResult.Applied, firstOutcome.Result);

                    // Redelivery must be idempotent (DuplicateDropped)
                    var dupOutcome = await decorator.HandleAsync(evt, (_, _) =>
                        throw new InvalidOperationException("Duplicate should not re-execute SaveLogin"), cancellationToken: ct);
                    Assert.Equal(ESagaInboxProcessingResult.DuplicateDropped, dupOutcome.Result);
                });

            int drained = await relay.ProcessBatchAsync();
            Assert.True(drained >= 1);

            await using (var conn = new NpgsqlConnection(PostgresAccountConnStr))
            {
                await conn.OpenAsync();
                await using var qLogin = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.acc_srv_account_login WHERE session_id = @sid;", conn);
                qLogin.Parameters.AddWithValue("sid", createdSessionId);
                Assert.Equal(1, Convert.ToInt32(await qLogin.ExecuteScalarAsync()));
            }
        }
        finally
        {
            await using var conn = new NpgsqlConnection(PostgresAccountConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.acc_srv_account_login WHERE session_id = @sid;
                DELETE FROM public.acc_srv_account WHERE id = @acc_id;
                DELETE FROM public.saga_outbox WHERE entity_key = @sid;
                DELETE FROM public.saga_inbox_entity_state WHERE composite_key = @sid;
                """, conn);
            cleanup.Parameters.AddWithValue("sid", createdSessionId ?? string.Empty);
            cleanup.Parameters.AddWithValue("acc_id", createdAccountId ?? Guid.Empty);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    [Trait("Category", "IntegrationClickHouse")]
    public async Task TC05B_SagaAuditFlushWorker_LiveClickHouseArchival_ShouldPersistToCustomTable()
    {
        string chConnStr = LiveTestEndpoints.ClickHouseConnStr;
        var chFactory = new ClickHouseFactoryWrapper(chConnStr, new ObjectPoolStore(), connectionNumber: 4, isUseCaching: false);

        var ping = await chFactory.ExecuteAsync("SELECT 1", []);
        Assert.True(ping?.Status == true, $"ClickHouse unreachable: {ping?.ErrorMessage}");

        await EnsureSagaSchemaAsync();
        var pgFactory = new PostgresFactoryWrapper(PostgresConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        string tempTable = $"saga_audit_m2_{Guid.NewGuid():N}";
        string qualifiedChTable = $"np_on_db.{tempTable}";
        string runActor = $"m2-ch-actor-{Guid.NewGuid():N}";

        try
        {
            var ddlRes = await chFactory.ExecuteAsync($"""
                CREATE TABLE {qualifiedChTable} (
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
                ) ENGINE = MergeTree()
                ORDER BY (entity_type, key_hash, created_at);
                """, []);
            Assert.True(ddlRes?.Status == true, "Failed to create isolated ClickHouse audit table.");

            var services = new ServiceCollection();
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            services.AddSingleton<IPostgresFactoryWrapper>(pgFactory);
            services.AddSingleton<IClickHouseFactoryWrapper>(chFactory);
            services.AddNpOnSaga()
                .WithDeltaAudit(opt => opt.Enabled = false)
                .WithClickHouseAuditArchival(opt =>
                {
                    opt.FailOpen = false;
                    opt.AuditTableName = qualifiedChTable;
                });

            using var sp = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            var channel = sp.GetRequiredService<SagaAuditChannel>();
            var flushWorker = sp.GetRequiredService<SagaAuditFlushWorker>();

            var audits = new[]
            {
                new SagaEntityAudit
                {
                    EntityTypeName = "orders",
                    KeyHash = 101L,
                    CompositeKey = "CH-K1",
                    OperationType = EMergeClassification.Inserted,
                    FromVersion = 0,
                    ToVersion = 1,
                    ChangedFieldsJson = null,
                    ActorId = runActor
                },
                new SagaEntityAudit
                {
                    EntityTypeName = "orders",
                    KeyHash = 102L,
                    CompositeKey = "CH-K2",
                    OperationType = EMergeClassification.Updated,
                    FromVersion = 1,
                    ToVersion = 2,
                    ChangedFieldsJson = "{\"balance\":{\"old\":100,\"new\":200}}",
                    ActorId = runActor
                },
                new SagaEntityAudit
                {
                    EntityTypeName = "orders",
                    KeyHash = 103L,
                    CompositeKey = "CH-K3",
                    OperationType = EMergeClassification.Updated,
                    FromVersion = 2,
                    ToVersion = 3,
                    ChangedFieldsJson = "{\"tier\":{\"old\":\"FREE\",\"new\":\"GOLD\"}}",
                    ActorId = runActor
                }
            };

            Assert.True(channel.TryWrite(new SagaAuditBatch(audits)));

            var flushRes = await flushWorker.FlushPendingWithResultAsync();
            Assert.True(flushRes.Status, flushRes.ErrorMessage);
            Assert.Equal(3, flushRes.FlushedCount);
            Assert.Equal(0, flushWorker.RetryBufferCount);

            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var qPg = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_entity_audit WHERE actor_id = @actor;", conn);
                qPg.Parameters.AddWithValue("actor", runActor);
                Assert.Equal(3, Convert.ToInt32(await qPg.ExecuteScalarAsync()));
            }

            using var qCh = await chFactory.ExecuteAsync(
                $"SELECT composite_key, operation, from_version, to_version, changed_fields_json, actor_id FROM {qualifiedChTable} ORDER BY to_version ASC;",
                []);
            Assert.True(qCh?.Status == true);
            var table = Assert.IsAssignableFrom<INpOnTableWrapper>(qCh);
            Assert.NotNull(table.RawData);
            Assert.Equal(3, table.RawData!.Count);

            Assert.Equal("CH-K1", table.RawData[0][0]?.ToString());
            Assert.Equal("INSERTED", table.RawData[0][1]?.ToString());
            Assert.Equal(0L, Convert.ToInt64(table.RawData[0][2]));
            Assert.Equal(1L, Convert.ToInt64(table.RawData[0][3]));
            Assert.Equal(string.Empty, table.RawData[0][4]?.ToString());
            Assert.Equal(runActor, table.RawData[0][5]?.ToString());

            Assert.Equal("CH-K2", table.RawData[1][0]?.ToString());
            Assert.Equal("UPDATED", table.RawData[1][1]?.ToString());
            Assert.Equal("{\"balance\":{\"old\":100,\"new\":200}}", table.RawData[1][4]?.ToString());

            Assert.Equal("CH-K3", table.RawData[2][0]?.ToString());
            Assert.Equal(3L, Convert.ToInt64(table.RawData[2][3]));
        }
        finally
        {
            await chFactory.ExecuteAsync($"DROP TABLE IF EXISTS {qualifiedChTable};", []);

            await using var conn = new NpgsqlConnection(PostgresConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("DELETE FROM public.saga_entity_audit WHERE actor_id = @actor;", conn);
            cleanup.Parameters.AddWithValue("actor", runActor);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task TC05C_MultiRowBatchOccConflict_ShouldAttributeExactConflictingEntityKeyAndVersion()
    {
        await EnsureSagaSchemaAsync();
        var factory = new PostgresFactoryWrapper(PostgresConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        using var auditChannel = new SagaAuditChannel(100);
        var accessor = new SagaRuntimeAccessor(new SagaRuntimeContext(auditChannel: auditChannel));

        await using (var conn = new NpgsqlConnection(PostgresConnStr))
        {
            await conn.OpenAsync();
            await using var ddl = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS public.saga_m2_merge_test (
                    id UUID PRIMARY KEY,
                    version_id BIGINT NOT NULL DEFAULT 1,
                    balance BIGINT NOT NULL DEFAULT 0,
                    nickname VARCHAR(128) NULL,
                    tier VARCHAR(64) NOT NULL DEFAULT 'FREE',
                    phone_number VARCHAR(32) NULL,
                    secret_note TEXT NULL
                );
                TRUNCATE TABLE public.saga_m2_merge_test;
                """, conn);
            await ddl.ExecuteNonQueryAsync();
        }

        var id0 = IndexerMode.CreateGuid();
        var id1 = IndexerMode.CreateGuid();
        var id2 = IndexerMode.CreateGuid();
        string runActor = $"m2-occ-batch-{Guid.NewGuid():N}";

        try
        {
            var seedBatch = new[]
            {
                new M2MergeAuditEntity { Id = id0, VersionId = 1, Balance = 100, Nickname = "R0", Tier = "FREE" },
                new M2MergeAuditEntity { Id = id1, VersionId = 1, Balance = 200, Nickname = "R1", Tier = "FREE" },
                new M2MergeAuditEntity { Id = id2, VersionId = 1, Balance = 300, Nickname = "R2", Tier = "FREE" }
            };

            var seedCommit = await factory.WithSaga(runActor, accessor)
                .MergeWithDeltaAudit(seedBatch)
                .CommitOrThrowAsync();
            Assert.True(seedCommit.Succeeded);
            Assert.Equal(3, seedCommit.InsertedCount);

            // Advance middle row (id1) to version 2 and first row (id0) to version 3? First advance id1 -> version 2 only.
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var bump1 = new NpgsqlCommand("UPDATE public.saga_m2_merge_test SET version_id = 2 WHERE id = @id;", conn);
                bump1.Parameters.AddWithValue("id", id1);
                await bump1.ExecuteNonQueryAsync();
            }

            // Scenario A: row 0 matches (v=1), row 1 conflicts (expected=1, actual=2), row 2 matches (v=1)
            var conflictMiddleBatch = new[]
            {
                new M2MergeAuditEntity { Id = id0, VersionId = 1, Balance = 50, Nickname = "R0-upd", Tier = "FREE" },
                new M2MergeAuditEntity { Id = id1, VersionId = 1, Balance = 50, Nickname = "R1-stale", Tier = "FREE" },
                new M2MergeAuditEntity { Id = id2, VersionId = 1, Balance = 50, Nickname = "R2-upd", Tier = "FREE" }
            };

            var exMid = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
                factory.WithSaga(runActor, accessor)
                    .TrackVersions<M2MergeAuditEntity>(conflictMiddleBatch)
                    .MergeWithDeltaAudit(conflictMiddleBatch)
                    .CommitOrThrowAsync());

            Assert.Equal("saga_m2_merge_test", exMid.EntityTypeName);
            Assert.Equal(id1.ToString("D"), exMid.EntityKey);
            Assert.Equal(1L, exMid.ExpectedVersion);
            Assert.Equal(2L, exMid.ActualVersion);

            // Verify rollback kept id0 and id2 at version 1 and balance untouched
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var chk = new NpgsqlCommand(
                    "SELECT version_id, balance FROM public.saga_m2_merge_test WHERE id = @id;", conn);
                chk.Parameters.AddWithValue("id", id0);
                await using var r = await chk.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal(1L, r.GetInt64(0));
                Assert.Equal(100L, r.GetInt64(1));
            }

            // Scenario B: row 0 conflicts (expected=1, actual=3), row 1 matches (expected=2, actual=2)
            await using (var conn = new NpgsqlConnection(PostgresConnStr))
            {
                await conn.OpenAsync();
                await using var bump0 = new NpgsqlCommand("UPDATE public.saga_m2_merge_test SET version_id = 3 WHERE id = @id;", conn);
                bump0.Parameters.AddWithValue("id", id0);
                await bump0.ExecuteNonQueryAsync();
            }

            var conflictFirstBatch = new[]
            {
                new M2MergeAuditEntity { Id = id0, VersionId = 1, Balance = 50, Nickname = "R0-stale", Tier = "FREE" },
                new M2MergeAuditEntity { Id = id1, VersionId = 2, Balance = 50, Nickname = "R1-ok", Tier = "FREE" }
            };

            var exFirst = await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
                factory.WithSaga(runActor, accessor)
                    .TrackVersions<M2MergeAuditEntity>(conflictFirstBatch)
                    .MergeWithDeltaAudit(conflictFirstBatch)
                    .CommitOrThrowAsync());

            Assert.Equal("saga_m2_merge_test", exFirst.EntityTypeName);
            Assert.Equal(id0.ToString("D"), exFirst.EntityKey);
            Assert.Equal(1L, exFirst.ExpectedVersion);
            Assert.Equal(3L, exFirst.ActualVersion);
        }
        finally
        {
            await using var conn = new NpgsqlConnection(PostgresConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.saga_outbox WHERE entity_type = 'saga_m2_merge_test';
                DELETE FROM public.saga_entity_audit WHERE actor_id = @actor;
                DROP TABLE IF EXISTS public.saga_m2_merge_test;
                """, conn);
            cleanup.Parameters.AddWithValue("actor", runActor);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
