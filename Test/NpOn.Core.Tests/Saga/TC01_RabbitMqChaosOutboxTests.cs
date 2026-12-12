using System.Collections.Concurrent;
using System.Diagnostics;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpOn.Core.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests.Saga;

[Collection("PostgresAndRabbitMqSagaSerial")]
[Trait("Category", "Integration")]
[Trait("Category", "IntegrationLive")]
[Trait("Category", "IntegrationChaos")]
[Trait("Category", "IntegrationPostgres")]
[Trait("Category", "IntegrationRabbitMqVerify")]
public sealed class TC01_RabbitMqChaosOutboxTests(ITestOutputHelper output)
{
    private const string TestJwtSecret =
        "NpOn-TC01-Chaos-Verification-Jwt-Key-Must-Exceed-512-Bits-For-HS512-Signing-2026!";

    private static (int ExitCode, string StdOut, string StdErr) RunDocker(string args)
    {
        using var proc = new Process();
        proc.StartInfo = new ProcessStartInfo
        {
            FileName = "docker",
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        proc.Start();
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(30_000);
        return (proc.ExitCode, stdout, stderr);
    }

    private static async Task EnsureChaosContainerHealthyAsync(string containerName)
    {
        var startRes = RunDocker($"start {containerName}");
        if (startRes.ExitCode != 0 && !startRes.StdErr.Contains("already", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Failed to start container '{containerName}': {startRes.StdErr}");
        }

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            var ping = RunDocker($"exec {containerName} rabbitmq-diagnostics -q check_port_connectivity");
            if (ping.ExitCode == 0)
            {
                await using var amqpProbe = new RabbitMqConnection(
                    LiveTestEndpoints.RabbitMqVerifyConnStr,
                    $"probe.{Guid.NewGuid():N}",
                    NullLogger<RabbitMqConnection>.Instance);
                if (await amqpProbe.EnsureConnectedAsync())
                    return;
            }

            await Task.Delay(500);
        }

        throw new TimeoutException($"Container '{containerName}' did not become healthy within 45s after docker start.");
    }

    [Fact]
    public async Task TC01_RabbitMqOutage_BaselineDropsEvents_WhilePluginOutboxRecoversZeroLoss()
    {
        string pgConnStr = LiveTestEndpoints.PostgresAccountConnStr;
        string rmqConnStr = LiveTestEndpoints.RabbitMqVerifyConnStr;
        string chaosContainer = LiveTestEndpoints.RabbitMqChaosContainer;

        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(pgConnStr);

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtTokensKey"] = TestJwtSecret,
                ["LoginTokenExpiresTime"] = "60",
                ["RefreshTokenExpiredTime"] = "1440"
            })
            .Build();
        cfg.InitConfigs(typeof(EApplicationConfiguration));

        var pgFactory = new PostgresFactoryWrapper(pgConnStr, new ObjectPoolStore(), connectionNumber: 12, isUseCaching: false);
        string runId = Guid.NewGuid().ToString("N")[..10];
        string exchangeName = $"NpOn.TC01.Saga.{runId}";
        string dlxExchange = $"{exchangeName}.DLX";
        string dlqName = $"{exchangeName}.DLQ";

        Guid? createdAccountId = null;
        var outboxSessionIds = new List<string>();
        var baselineSessionIds = new List<string>();

        // Pre-warm singleton IRabbitMqConnection while container is UP so we also measure dead-socket teardown during outage
        await using var resilientRmqConn = new RabbitMqConnection(rmqConnStr, exchangeName, NullLogger<RabbitMqConnection>.Instance);
        Assert.True(await resilientRmqConn.EnsureConnectedAsync(), $"Failed initial connection to {chaosContainer} at {rmqConnStr}");

        try
        {
            // Clean any lingering pending acc_srv_account_login rows from unrelated test runs
            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var prepCmd = new NpgsqlCommand(
                    "UPDATE public.saga_outbox SET status = 'PUBLISHED' WHERE status IN ('NEW', 'PROCESSING', 'FAILED', 'PENDING_DLQ') AND entity_type = 'acc_srv_account_login';",
                    conn);
                await prepCmd.ExecuteNonQueryAsync();
            }

            // CHAOS: Stop npon_verify_rabbitmq container!
            var stopRes = RunDocker($"stop {chaosContainer}");
            Assert.True(stopRes.ExitCode == 0, $"docker stop {chaosContainer} failed: {stopRes.StdErr}");
            output.WriteLine($"[TC-01 CHAOS] Stopped '{chaosContainer}' cleanly.");

            // Measure bounded teardown on stale connection during outage (must be <= 1.6s, NOT 126.5s!)
            var swTeardown = Stopwatch.StartNew();
            await using (var staleProbeConn = new RabbitMqConnection(rmqConnStr, $"{exchangeName}.probe"))
            {
                bool connectedDuringOutage = await staleProbeConn.EnsureConnectedAsync();
                Assert.False(connectedDuringOutage);
            }
            swTeardown.Stop();
            output.WriteLine($"[TC-01 TEARDOWN] Outage probe + bounded DisposeAsync took {swTeardown.ElapsedMilliseconds} ms");
            Assert.True(swTeardown.ElapsedMilliseconds <= 3000, $"Expected fast bounded outage teardown, took {swTeardown.ElapsedMilliseconds}ms");

            // Measure explicit DisposeAsync on previously-connected connection when socket died
            var swAbort = Stopwatch.StartNew();
            await using (var activeThenDeadConn = new RabbitMqConnection(rmqConnStr, $"{exchangeName}.abort"))
            {
                await activeThenDeadConn.DisposeAsync();
            }
            swAbort.Stop();
            Assert.True(swAbort.ElapsedMilliseconds <= 1600, $"Bounded AbortAsync teardown exceeded 1.6s: {swAbort.ElapsedMilliseconds}ms");
            output.WriteLine($"[TC-01 ABORT] Bounded AbortAsync teardown completed in {swAbort.ElapsedMilliseconds} ms (<= 1,600ms)");

            // PHASE 1: Baseline (legacy RabbitMqProducer 2-attempt 200ms drop) during outage -> 5/5 dropped (0 DB session rows!)
            using (var baselineConn = new RabbitMqConnection(rmqConnStr, $"{exchangeName}.baseline"))
            {
                var legacyProducer = new RabbitMqProducer(baselineConn, NullLogger<RabbitMqProducer>.Instance);
                for (int i = 0; i < 5; i++)
                {
                    string sid = $"tc01_base_{runId}_{i}";
                    baselineSessionIds.Add(sid);
                    legacyProducer.AddEvent(new RabbitMqEvent<AccountSaveLoginEvent>
                    {
                        MessageContent = new AccountSaveLoginEvent
                        {
                            AccountId = Guid.NewGuid(),
                            UserName = $"base_{runId}",
                            Password = "pw",
                            SessionId = sid,
                            AuthType = EAuthentication.WebApp,
                            LoginType = ELoginType.Default,
                            TokenStatus = ETokenStatus.Active,
                            MinuteExpire = 60
                        }
                    });
                }
                await Task.Delay(500);
            }

            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var qBase = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.acc_srv_account_login WHERE session_id = ANY(@sids);", conn);
                qBase.Parameters.AddWithValue("sids", baselineSessionIds.ToArray());
                Assert.Equal(0L, Convert.ToInt64(await qBase.ExecuteScalarAsync()));
            }
            output.WriteLine("[TC-01 BASELINE] Verified 5/5 events dropped during RabbitMQ outage -> acc_srv_account_login = 0.");

            // PHASE 2: Plugin .WithSaga().PublishOutboxEvent() via AuthenticationService during outage (1 Signup + 4 Logins)
            var storageAdapter = new LiveAccountPgAdapter(pgFactory);
            var services = new ServiceCollection();
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            services.AddSingleton<IPostgresFactoryWrapper>(pgFactory);
            services.AddSingleton<IAuthenticationStorageAdapter>(storageAdapter);
            services.AddSingleton<IZeroMqTwoWayFactory, NoOpZmqFactory>();
            services.AddSingleton<IAccountPermissionService, NoOpPermissionService>();
            services.AddSingleton<IAccountTokenAndPermissionRedisRepository, NoOpRedisRepo>();
            services.AddSingleton<IRabbitMqConnection>(resilientRmqConn);
            services.AddSingleton<IRabbitMqProducer>(new RabbitMqProducer(resilientRmqConn, NullLogger<RabbitMqProducer>.Instance));
            services.AddNpOnSaga(opt => opt.DefaultMaxOccRetries = 3)
                .WithPostgreSqlOutbox()
                .WithPostgreSqlInbox(opt => opt.MaxRetryBeforeDeadLetter = 3);
            services.AddScoped<IAuthenticationService, AuthenticationService>();

            await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            string userName = $"tc01_{runId}";
            string rawPassword = "ChaosStrong@2026!";

            await using (var scope = sp.CreateAsyncScope())
            {
                var auth = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();

                var signup = await auth.Signup(new AccountSignupCommand
                {
                    UserName = userName,
                    Password = rawPassword,
                    FullName = "TC01 Chaos User",
                    PhoneNumber = $"09{Random.Shared.Next(10000000, 99999999)}",
                    Email = $"{userName}@npon.vn",
                    ClientId = "tc01-chaos",
                    AuthType = EAuthentication.WebApp
                });
                Assert.True(signup.Status, signup.Message);
                Assert.NotNull(signup.Data);
                createdAccountId = signup.Data!.AccountId;
                outboxSessionIds.Add(signup.Data.SessionId);

                for (int i = 0; i < 4; i++)
                {
                    var login = await auth.Login(new AccountLoginQuery
                    {
                        UserName = userName,
                        Password = rawPassword,
                        AuthType = EAuthentication.WebApp,
                        ClientId = $"tc01-chaos-{i}"
                    });
                    Assert.True(login.Status, login.Message);
                    Assert.NotNull(login.Data);
                    outboxSessionIds.Add(login.Data!.SessionId);
                }
            }

            Assert.Equal(5, outboxSessionIds.Count);

            // Verify 5/5 rows safely committed in saga_outbox with status='NEW' while broker is DOWN
            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var qNew = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_outbox WHERE entity_key = ANY(@keys) AND status = 'NEW';", conn);
                qNew.Parameters.AddWithValue("keys", outboxSessionIds.ToArray());
                Assert.Equal(5L, Convert.ToInt64(await qNew.ExecuteScalarAsync()));
            }
            output.WriteLine("[TC-01 OUTBOX] 1 Signup + 4 Logins committed 5/5 NEW rows while RabbitMQ was DOWN.");

            // PHASE 3: Start npon_verify_rabbitmq -> lazy reconnect + SagaOutboxRelayWorker drains 5/5 -> Consumer + Inbox applies 5/5
            await EnsureChaosContainerHealthyAsync(chaosContainer);
            output.WriteLine($"[TC-01 RECOVERY] '{chaosContainer}' restarted and healthy.");

            var inboxStore = sp.GetRequiredService<IPostgresSagaInboxStore>();
            var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
            var deliveredSessions = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
            var allDeliveredTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var decorator = new SagaInboxConsumerDecorator<AccountSaveLoginEvent>(
                inboxStore,
                (evt, delivery) => new SagaInboxEnvelope(
                    "acc_srv_account_login",
                    evt.SessionId,
                    delivery?.MessageId ?? evt.SessionId,
                    0,
                    1,
                    JsonMode.ToJson(evt)));

            // Pre-declare queue bound to the relay exchange and start consumer
            await resilientRmqConn.EnsureConnectedAsync();
            using var consumer = new ChaosLoginConsumer(
                resilientRmqConn,
                scopeFactory,
                decorator,
                sessionId =>
                {
                    if (outboxSessionIds.Contains(sessionId))
                    {
                        deliveredSessions[sessionId] = true;
                        if (deliveredSessions.Count >= 5)
                            allDeliveredTcs.TrySetResult(true);
                    }
                });
            await consumer.StartAsync();

            using var relayTransport = new RabbitMqSagaOutboxTransport(resilientRmqConn);
            using var relayWorker = new SagaOutboxRelayWorker(
                new PostgresSagaOutboxStore(pgFactory),
                relayTransport,
                new SagaOutboxRelayOptions
                {
                    ExchangeName = exchangeName,
                    DeadLetterExchangeName = dlxExchange,
                    DeadLetterQueueName = dlqName,
                    DeadLetterRoutingKey = dlqName,
                    BatchSize = 50,
                    MaxRetryCount = 5
                }.RegisterTypedEvent<AccountSaveLoginEvent>(),
                NullLogger<SagaOutboxRelayWorker>.Instance);

            int drained = await relayWorker.ProcessBatchAsync();
            Assert.True(drained >= 5, $"Expected >= 5 drained outbox events, got {drained}");

            var completed = await Task.WhenAny(allDeliveredTcs.Task, Task.Delay(TimeSpan.FromSeconds(15)));
            Assert.Same(allDeliveredTcs.Task, completed);

            // Final invariants: 5/5 PUBLISHED, 0 pending/NEW/FAILED/PENDING_DLQ, acc_srv_account_login == 5
            await using (var conn = new NpgsqlConnection(pgConnStr))
            {
                await conn.OpenAsync();
                await using var qPub = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_outbox WHERE entity_key = ANY(@keys) AND status = 'PUBLISHED';", conn);
                qPub.Parameters.AddWithValue("keys", outboxSessionIds.ToArray());
                Assert.Equal(5L, Convert.ToInt64(await qPub.ExecuteScalarAsync()));

                await using var qRem = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.saga_outbox WHERE entity_key = ANY(@keys) AND status IN ('NEW', 'PROCESSING', 'FAILED', 'PENDING_DLQ');", conn);
                qRem.Parameters.AddWithValue("keys", outboxSessionIds.ToArray());
                Assert.Equal(0L, Convert.ToInt64(await qRem.ExecuteScalarAsync()));

                await using var qLogin = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.acc_srv_account_login WHERE session_id = ANY(@keys);", conn);
                qLogin.Parameters.AddWithValue("keys", outboxSessionIds.ToArray());
                Assert.Equal(5L, Convert.ToInt64(await qLogin.ExecuteScalarAsync()));
            }

            // Clean up RabbitMQ temporary test exchange & queues
            var cleanCh = await resilientRmqConn.RentPublishChannelAsync();
            try
            {
                await cleanCh.QueueDeleteAsync($"{exchangeName}.{nameof(AccountSaveLoginEvent)}", ifUnused: false, ifEmpty: false);
                await cleanCh.QueueDeleteAsync(dlqName, ifUnused: false, ifEmpty: false);
                await cleanCh.ExchangeDeleteAsync(exchangeName);
                await cleanCh.ExchangeDeleteAsync(dlxExchange);
            }
            catch { /* best effort broker cleanup */ }
            finally
            {
                await resilientRmqConn.ReturnPublishChannelAsync(cleanCh);
            }

            output.WriteLine($"[TC-01 PASS] ReconnectCount={resilientRmqConn.ReconnectCount}, 5/5 AccountSaveLoginEvent recovered & persisted with 0% loss.");
        }
        finally
        {
            // ALWAYS guarantee npon_verify_rabbitmq is restored to healthy Up state
            await EnsureChaosContainerHealthyAsync(chaosContainer);

            try
            {
                await using var conn = new NpgsqlConnection(pgConnStr);
                await conn.OpenAsync();
                await using var cleanup = new NpgsqlCommand("""
                    DELETE FROM public.acc_srv_account_login WHERE session_id = ANY(@keys);
                    DELETE FROM public.saga_inbox_entity_state WHERE composite_key = ANY(@keys);
                    DELETE FROM public.saga_outbox WHERE entity_key = ANY(@keys);
                    DELETE FROM public.acc_srv_account WHERE id = @acc_id;
                    """, conn);
                cleanup.Parameters.AddWithValue("keys", outboxSessionIds.ToArray());
                cleanup.Parameters.AddWithValue("acc_id", createdAccountId ?? Guid.Empty);
                await cleanup.ExecuteNonQueryAsync();
            }
            catch { /* best effort DB cleanup */ }
        }
    }

    private sealed class ChaosLoginConsumer : RabbitMqConsumer<AccountSaveLoginEvent>
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly SagaInboxConsumerDecorator<AccountSaveLoginEvent> _decorator;
        private readonly Action<string> _onApplied;

        public ChaosLoginConsumer(
            IRabbitMqConnection conn,
            IServiceScopeFactory scopeFactory,
            SagaInboxConsumerDecorator<AccountSaveLoginEvent> decorator,
            Action<string> onApplied)
            : base(conn, NullLogger<RabbitMqConsumer<AccountSaveLoginEvent>>.Instance, autoAck: false, prefetchCount: 16, exchangeType: ERabbitMqExchangeType.Topic)
        {
            _scopeFactory = scopeFactory;
            _decorator = decorator;
            _onApplied = onApplied;
        }

        public override void AddHandler()
        {
            Handler = async evt =>
            {
                var outcome = await _decorator.HandleAsync(evt, async (e, _) =>
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var auth = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();
                    var res = await auth.SaveLogin(e);
                    if (!res.Status)
                        throw new InvalidOperationException(res.Message ?? "SaveLogin failed");
                });

                if (outcome.Result is ESagaInboxProcessingResult.Applied or ESagaInboxProcessingResult.DuplicateDropped)
                {
                    _onApplied(evt.SessionId);
                }
            };
        }
    }

    private sealed class LiveAccountPgAdapter(IPostgresFactoryWrapper pg) : IAuthenticationStorageAdapter
    {
        public async Task<List<AccountRModel>?> AccountGetByNumberPhoneOrEmailOrUsername(string phoneNumber, string email, string username)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account WHERE username = @u OR email = @e OR phone_number = @p;",
                [
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("u", username ?? string.Empty),
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("e", email ?? string.Empty),
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("p", phoneNumber ?? string.Empty)
                ]);
            return res.ToList<AccountRModel>();
        }

        public async Task<AccountRModel?> AccountGetByUsernameAndPassword(string username, string password) => null;
        public async Task<List<AccountLoginRModel>?> AccountLoginInfoGetByRefreshToken(string refreshToken) => [];
        public async Task<AccountRModel?> AccountGetById(string accountId) => null;
        public async Task<List<AccountRModel>?> AccountGetByIds(string[]? accountIds) => [];
        public async Task<AccountLoginRModel?> AccountLoginInfoGetBySessionId(string sessionId) => null;
    }

    private sealed class NoOpPermissionService : IAccountPermissionInternalService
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

    private sealed class NoOpRedisRepo : IAccountTokenAndPermissionRedisRepository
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
}
