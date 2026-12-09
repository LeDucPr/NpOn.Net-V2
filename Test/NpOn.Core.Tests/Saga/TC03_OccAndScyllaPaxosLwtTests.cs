using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.Saga;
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
public sealed class TC03_OccAndScyllaPaxosLwtTests(ITestOutputHelper output)
{
    [TableLoader("saga_verify_occ_accounts")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = true, EmitAuditByDefault = false)]
    public sealed record PgOccAccountEntity : BaseDomain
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
    public async Task TC03_Postgres_4WayOccRace_WithOccRetry_And_20OpposingLocks_ZeroDeadlock()
    {
        string pgConnStr = LiveTestEndpoints.PostgresVerifyConnStr;
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(pgConnStr);

        var pg = new PostgresFactoryWrapper(pgConnStr, new ObjectPoolStore(), connectionNumber: 32, isUseCaching: false);

        await using (var conn = new NpgsqlConnection(pgConnStr))
        {
            await conn.OpenAsync();
            await using var ddl = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS public.saga_verify_occ_accounts (
                    id UUID PRIMARY KEY,
                    version_id BIGINT NOT NULL DEFAULT 1,
                    balance BIGINT NOT NULL DEFAULT 0
                );
                """, conn);
            await ddl.ExecuteNonQueryAsync();
        }

        Guid sharedId = IndexerMode.CreateGuid();
        Guid pairA = IndexerMode.CreateGuid();
        Guid pairB = IndexerMode.CreateGuid();
        string runKeyPrefix = $"tc03_{Guid.NewGuid():N}";

        try
        {
            // Seed shared OCC account (v=1) and deadlock-pair accounts (A & B)
            var seedRes = await pg.WithSaga()
                .WithoutOutbox()
                .MergeWithDeltaAudit([
                    new PgOccAccountEntity { Id = sharedId, VersionId = 1, Balance = 1000 },
                    new PgOccAccountEntity { Id = pairA, VersionId = 1, Balance = 5000 },
                    new PgOccAccountEntity { Id = pairB, VersionId = 1, Balance = 5000 }
                ])
                .CommitOrThrowAsync();
            Assert.Equal(3, seedRes.InsertedCount);

            // 1. 4-way concurrent OCC race on expectedVersion = 1 -> 1 winner (v=2), 3 rolled back (0 leaked outbox rows!)
            int winners = 0;
            int conflicts = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var occTasks = Enumerable.Range(0, 4).Select(async i =>
            {
                await gate.Task.ConfigureAwait(false);
                try
                {
                    var res = await pg.WithSaga()
                        .WithLock($"occ:{sharedId:D}")
                        .TrackVersion<PgOccAccountEntity>(sharedId, 1)
                        .MergeWithDeltaAudit([new PgOccAccountEntity { Id = sharedId, VersionId = 1, Balance = 1100 + i }])
                        .PublishOutboxEvent("saga_verify_occ_accounts", $"{runKeyPrefix}:occ:{i}", new { attempt = i }, 1, 2)
                        .CommitOrThrowAsync();
                    if (res.Succeeded)
                        Interlocked.Increment(ref winners);
                }
                catch (SagaConcurrencyConflictException ex)
                {
                    Assert.Equal(EErrorCode.ConcurrencyConflict, ex.ErrorCode);
                    Interlocked.Increment(ref conflicts);
                }
            }).ToArray();

            gate.SetResult();
            await Task.WhenAll(occTasks);

            Assert.Equal(1, winners);
            Assert.Equal(3, conflicts);
            Assert.Equal(2L, await pg.ReadVersionAsync("public.saga_verify_occ_accounts", "id", sharedId, "version_id"));

            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var outboxCheck = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_outbox WHERE entity_key LIKE @p;", conn);
                outboxCheck.Parameters.AddWithValue("p", $"{runKeyPrefix}:occ:%");
                Assert.Equal(1L, Convert.ToInt64(await outboxCheck.ExecuteScalarAsync()));
            }
            output.WriteLine("[TC-03 PG OCC] 4-way race -> 1 winner (v=2), 3 losers rolled back with 0 leaked outbox rows.");

            // 2. WithOccRetryAsync recovers v=2 -> v=3 cleanly
            var retryResp = new CommonResponse();
            int attempts = 0;
            await pg.WithOccRetryAsync(retryResp, async ct =>
            {
                int currentAttempt = Interlocked.Increment(ref attempts);
                long expectedVer = currentAttempt == 1 ? 1L : 2L; // 1st attempt simulates stale read v=1; retry reads v=2
                await pg.WithSaga()
                    .WithoutOutbox()
                    .TrackVersion<PgOccAccountEntity>(sharedId, expectedVer)
                    .MergeWithDeltaAudit([new PgOccAccountEntity { Id = sharedId, VersionId = expectedVer, Balance = 1500 }])
                    .CommitOrThrowAsync(ct);
                retryResp.SetSuccess();
            }, maxRetries: 3);

            Assert.True(retryResp.Status, retryResp.Message);
            Assert.Equal(2, attempts);
            Assert.Equal(3L, await pg.ReadVersionAsync("public.saga_verify_occ_accounts", "id", sharedId, "version_id"));
            output.WriteLine("[TC-03 PG RETRY] WithOccRetryAsync succeeded v=2 -> v=3.");

            // 3. 20 opposing multi-entity transfers (A->B and B->A) with canonical 64-bit pg_advisory_xact_lock ordering -> 0 deadlocks (40P01)
            int deadlockExceptions = 0;
            int lockWins = 0;
            var lockGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var lockTasks = Enumerable.Range(0, 20).Select(async i =>
            {
                await lockGate.Task.ConfigureAwait(false);
                string keyA = $"acct:{pairA:D}";
                string keyB = $"acct:{pairB:D}";
                // Intentionally reverse parameter order on odd tasks to verify canonical Hash64 sorting prevents 40P01 deadlocks
                string[] keys = i % 2 == 0 ? [keyA, keyB] : [keyB, keyA];
                try
                {
                    await pg.WithSaga()
                        .WithoutOutbox()
                        .WithLock(keys)
                        .PublishOutboxEvent("saga_verify_occ_accounts", $"{runKeyPrefix}:lock:{i}", new { transfer = i }, 0, 1)
                        .CommitOrThrowAsync();
                    Interlocked.Increment(ref lockWins);
                }
                catch (PostgresException pgEx) when (pgEx.SqlState == PostgresErrorCodes.DeadlockDetected)
                {
                    Interlocked.Increment(ref deadlockExceptions);
                }
            }).ToArray();

            lockGate.SetResult();
            await Task.WhenAll(lockTasks);

            Assert.Equal(0, deadlockExceptions);
            Assert.Equal(20, lockWins);
            output.WriteLine("[TC-03 PG LOCK] 20 opposing 64-bit pg_advisory_xact_lock TXs completed with 0 deadlocks (40P01).");
        }
        finally
        {
            await using var conn = new NpgsqlConnection(pgConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.saga_outbox WHERE entity_key LIKE @p;
                DELETE FROM public.saga_verify_occ_accounts WHERE id = ANY(@ids);
                """, conn);
            cleanup.Parameters.AddWithValue("p", $"{runKeyPrefix}%");
            cleanup.Parameters.AddWithValue("ids", new[] { sharedId, pairA, pairB });
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
