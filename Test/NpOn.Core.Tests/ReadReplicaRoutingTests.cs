using System.Data;
using Common.Applications.ApplicationsExtensions.NpOn.PostgresAppExtUse;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Commands;
using Common.Infrastructures.NpOn.MongoDbExtCm.Bsons;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.RedisExtCm.Commands;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using StackExchange.Redis;

namespace NpOn.Core.Tests;

public sealed class ReadReplicaRoutingTests
{
    private sealed class StubDriverFactory : IDbDriverFactory
    {
        public string Id { get; }
        public bool IsDisposed { get; set; }
        public string DriverOptionKey => Id;
        public EDbPoolStrategy PoolStrategy => EDbPoolStrategy.NativeDriverPool;
        public int GetConnectionCalls;

        public StubDriverFactory(string id) => Id = id;

        public EDb GetDbType() => EDb.Postgres;
        public long ConnectionTimeoutSessions() => 5;
        public int GetConnectionNumbers => 1;
        public int GetAliveConnectionNumbers => 1;
        public List<NpOnDbConnection>? ValidConnections => [];
        public NpOnDbConnection? FirstValidConnection => null;
        public IDbDriverFactory WithDatabaseType(EDb dbType) => this;
        public IDbDriverFactory WithOption(INpOnConnectOption option) => this;
        public IDbDriverFactory CreateConnections(int connectionNumber = 1) => this;
        public Task<int> OpenConnections(int connectionNumber = 1, bool isAutoFixConnectionNumber = true, bool isUseException = false) => Task.FromResult(1);
        public Task<IDbDriverFactory> Reset(bool isResetParameters = false) => Task.FromResult<IDbDriverFactory>(this);
        public ValueTask<NpOnDbConnection?> GetConnectionAsync() => GetConnectionAsync(CancellationToken.None);
        public ValueTask<NpOnDbConnection?> GetConnectionAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref GetConnectionCalls);
            return ValueTask.FromException<NpOnDbConnection?>(new NotSupportedException("Stub factory does not open real sockets."));
        }

        public void ReleaseConnection(NpOnDbConnection connection) { }
        public ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection) => ValueTask.CompletedTask;
    }

    private sealed class FakeReplicaDriver : NpOnDbDriver
    {
        private readonly Func<IBaseNpOnDbCommand?, Task<INpOnWrapperResult>> _executeHandler;
        private readonly Func<IBaseNpOnDbCommand?, Task<object>>? _queryHandler;
        public int ExecuteCalls;
        public int QueryCalls;

        public FakeReplicaDriver(
            INpOnConnectOption option,
            Func<IBaseNpOnDbCommand?, Task<INpOnWrapperResult>> executeHandler,
            Func<IBaseNpOnDbCommand?, Task<object>>? queryHandler = null) : base(option)
        {
            _executeHandler = executeHandler;
            _queryHandler = queryHandler;
        }

        public override string Name { get; set; } = "FakeReplicaDriver";
        public override string Version { get; set; } = "1.0";
        public override bool IsValidSession => true;

        public override Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task DisconnectAsync() => Task.CompletedTask;

        public override Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
        {
            Interlocked.Increment(ref ExecuteCalls);
            return _executeHandler(command);
        }

        public override async Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand? command) where T : class
        {
            Interlocked.Increment(ref QueryCalls);
            if (_queryHandler != null)
            {
                return (List<T>)await _queryHandler(command).ConfigureAwait(false);
            }

            INpOnWrapperResult res = await _executeHandler(command).ConfigureAwait(false);
            if (!res.Status && res.LastException != null)
                throw res.LastException;
            return [];
        }
    }

    private sealed class FakeExecutorDriverFactory : IDbDriverFactory, IAsyncDisposable
    {
        private readonly FakeReplicaDriver _driver;
        public string Id { get; }
        public bool IsDisposed { get; private set; }
        public int DisposeCalls;
        public int AcquireCalls;
        public int ExecuteCalls => _driver.ExecuteCalls;
        public int QueryCalls => _driver.QueryCalls;

        public FakeExecutorDriverFactory(
            string id,
            Func<IBaseNpOnDbCommand?, Task<INpOnWrapperResult>> executeHandler,
            Func<IBaseNpOnDbCommand?, Task<object>>? queryHandler = null)
        {
            Id = id;
            var opt = new PostgresConnectOption().SetConnectionString($"Host=127.0.0.1;Database={id};Username=u;Password=p");
            _driver = new FakeReplicaDriver(opt, executeHandler, queryHandler);
        }

        public string DriverOptionKey => Id;
        public int GetConnectionNumbers => 1;
        public int GetAliveConnectionNumbers => IsDisposed ? 0 : 1;
        public List<NpOnDbConnection>? ValidConnections => [];
        public NpOnDbConnection? FirstValidConnection => null;
        public EDb GetDbType() => EDb.Postgres;
        public long ConnectionTimeoutSessions() => 5;
        public IDbDriverFactory WithDatabaseType(EDb eDb) => this;
        public IDbDriverFactory WithOption(INpOnConnectOption option) => this;
        public IDbDriverFactory CreateConnections(int connectionNumber = 1) => this;
        public Task<IDbDriverFactory> Reset(bool isResetParameters = false) => Task.FromResult<IDbDriverFactory>(this);
        public Task<int> OpenConnections(int connectionNumber = 1, bool isAutoFixConnectionNumber = true, bool isUseException = false)
            => Task.FromResult(1);

        public ValueTask<NpOnDbConnection?> GetConnectionAsync() => GetConnectionAsync(CancellationToken.None);

        public ValueTask<NpOnDbConnection?> GetConnectionAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            Interlocked.Increment(ref AcquireCalls);
            return ValueTask.FromResult<NpOnDbConnection?>(new NpOnDbConnection<FakeReplicaDriver>(_driver));
        }

        public void ReleaseConnection(NpOnDbConnection connection) { }
        public ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref DisposeCalls);
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakePrimaryPostgresWrapper : BaseDbFactoryWrapper, IPostgresFactoryWrapper, IActionGenerator
    {
        public int PrimaryExecuteCalls;
        public int PrimaryQueryCalls;
        public int PrimaryDisposeCalls;
        public IBaseNpOnDbCommand? LastCommand;

        public FakePrimaryPostgresWrapper()
        {
            DbType = EDb.Postgres;
        }

        public new Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            Interlocked.Increment(ref PrimaryExecuteCalls);
            LastCommand = dbCommand;
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public new Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters)
        {
            Interlocked.Increment(ref PrimaryExecuteCalls);
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public new Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class
        {
            Interlocked.Increment(ref PrimaryQueryCalls);
            LastCommand = dbCommand;
            return Task.FromResult(new List<T>());
        }

        public new Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class
        {
            Interlocked.Increment(ref PrimaryQueryCalls);
            return Task.FromResult(new List<T>());
        }

        public new Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
        {
            Interlocked.Increment(ref PrimaryExecuteCalls);
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public new Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters)
            => ExecuteAsync(funcName, parameters ?? []);

        public new Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands)
            => Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(new());

        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand? TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();

        public override ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref PrimaryDisposeCalls);
            return base.DisposeAsync();
        }
    }

    private sealed class SampleRowDto
    {
        public string Source { get; set; } = string.Empty;
    }

    [Fact]
    public void QueryAccessMode_ToDbAccessMode_FailsSafeToPrimaryExceptExplicitRead()
    {
        Assert.Equal(EDbAccessMode.Write, EQueryAccessMode.Unspecified.ToDbAccessMode());
        Assert.Equal(EDbAccessMode.Read, EQueryAccessMode.Read.ToDbAccessMode());
        Assert.Equal(EDbAccessMode.Write, EQueryAccessMode.ReadPrimary.ToDbAccessMode());
        Assert.Equal(EDbAccessMode.Write, EQueryAccessMode.Write.ToDbAccessMode());
    }

    [Fact]
    public void ReplicaPoolRouter_RoundRobin_DistributesEvenlyAndPinsWriteToPrimary()
    {
        var r0 = new StubDriverFactory("r0");
        var r1 = new StubDriverFactory("r1");
        var r2 = new StubDriverFactory("r2");

        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1), (r2, "r2", 1)],
            EReplicaLoadBalancePolicy.RoundRobin);

        // Write & Unspecified must return null (Primary)
        Assert.Null(router.SelectReplicaFactory(EDbAccessMode.Write, out int writeSlot));
        Assert.Equal(ReplicaPoolRouter.PrimarySlotIndex, writeSlot);
        Assert.Null(router.SelectReplicaFactory(EDbAccessMode.Unspecified, out int unspecSlot));
        Assert.Equal(ReplicaPoolRouter.PrimarySlotIndex, unspecSlot);

        var picks = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            var f = router.SelectReplicaFactory(EDbAccessMode.Read, out int slot);
            Assert.NotNull(f);
            Assert.InRange(slot, 0, 2);
            picks.Add(((StubDriverFactory)f!).Id);
        }

        Assert.Equal(["r0", "r1", "r2", "r0", "r1", "r2"], picks);
    }

    [Fact]
    public void ReplicaPoolRouter_WeightedRoundRobin_HonorsWeights()
    {
        var r0 = new StubDriverFactory("r0");
        var r1 = new StubDriverFactory("r1");

        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 2)],
            EReplicaLoadBalancePolicy.WeightedRoundRobin);

        int r0Count = 0;
        int r1Count = 0;
        for (int i = 0; i < 30; i++)
        {
            var f = (StubDriverFactory)router.SelectReplicaFactory(EDbAccessMode.Read, out _)!;
            if (f.Id == "r0") r0Count++;
            else if (f.Id == "r1") r1Count++;
        }

        Assert.Equal(10, r0Count);
        Assert.Equal(20, r1Count);
    }

    [Fact]
    public void ReplicaPoolRouter_LeastActive_RoutesToLowestInFlightSlot()
    {
        var r0 = new StubDriverFactory("r0");
        var r1 = new StubDriverFactory("r1");

        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1)],
            EReplicaLoadBalancePolicy.LeastActive);

        router.EnterSlot(0);
        router.EnterSlot(0);
        router.EnterSlot(1);

        var picked = (StubDriverFactory)router.SelectReplicaFactory(EDbAccessMode.Read, out int slot)!;
        Assert.Equal("r1", picked.Id);
        Assert.Equal(1, slot);

        router.ExitSlot(0);
        router.ExitSlot(0);
        router.ExitSlot(1);
    }

    [Fact]
    public void ReplicaPoolRouter_CircuitBreaker_SkipsUnhealthyAndFallsBackToPrimaryThenRecovers()
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        var r0 = new StubDriverFactory("r0");
        var r1 = new StubDriverFactory("r1");

        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1)],
            EReplicaLoadBalancePolicy.RoundRobin,
            fallbackToPrimaryOnFailure: true,
            failureThresholdBeforeCircuitOpen: 2,
            unhealthyCooldownSeconds: 10,
            utcNowTicksProvider: () => nowTicks);

        // Trip r0
        router.RecordFailure(0);
        router.RecordFailure(0);

        for (int i = 0; i < 4; i++)
        {
            var f = (StubDriverFactory)router.SelectReplicaFactory(EDbAccessMode.Read, out int slot)!;
            Assert.Equal("r1", f.Id);
            Assert.Equal(1, slot);
        }

        // Trip r1 too -> falls back to Primary (null)
        router.RecordFailure(1);
        router.RecordFailure(1);
        Assert.Null(router.SelectReplicaFactory(EDbAccessMode.Read, out int fallbackSlot));
        Assert.Equal(ReplicaPoolRouter.PrimarySlotIndex, fallbackSlot);

        // Advance past cooldown -> replicas recover
        nowTicks += TimeSpan.FromSeconds(11).Ticks;
        var recovered = router.SelectReplicaFactory(EDbAccessMode.Read, out int recoveredSlot);
        Assert.NotNull(recovered);
        Assert.InRange(recoveredSlot, 0, 1);
    }

    [Fact]
    public void ReplicaPoolRouter_HotPath_10000Selections_ZeroGen2Gc()
    {
        var r0 = new StubDriverFactory("r0");
        var r1 = new StubDriverFactory("r1");
        var r2 = new StubDriverFactory("r2");

        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 2), (r2, "r2", 1)],
            EReplicaLoadBalancePolicy.WeightedRoundRobin);

        // Warmup
        for (int i = 0; i < 100; i++)
            _ = router.SelectReplicaFactory(EDbAccessMode.Read, out _);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        int gen2Before = GC.CollectionCount(2);

        for (int i = 0; i < 10_000; i++)
        {
            var f = router.SelectReplicaFactory(EDbAccessMode.Read, out int slot);
            Assert.NotNull(f);
            router.EnterSlot(slot);
            router.ExitSlot(slot);
        }

        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        Assert.Equal(0, gen2Delta);
    }

    [Theory]
    [InlineData("SELECT * FROM acc_srv_account WHERE id = @id", true)]
    [InlineData("WITH filtered AS (SELECT * FROM crm_srv_product) SELECT * FROM filtered", true)]
    [InlineData("WITH moved AS (DELETE FROM acc_srv_account_login RETURNING *) INSERT INTO acc_srv_account_login_hist SELECT * FROM moved; UPDATE acc_srv_account_login SET last_sync_date = NOW();", false)]
    [InlineData("SELECT pg_advisory_xact_lock(@__saga_lock_id);", false)]
    [InlineData("SELECT * FROM acc_srv_account WHERE id = @id FOR UPDATE", false)]
    [InlineData("SELECT nextval('seq_order_id')", false)]
    [InlineData("SELECT 1; DELETE FROM acc_srv_account;", false)]
    [InlineData("INSERT INTO public.ques_srv_survey VALUES (1)", false)]
    [InlineData("CALL ensure_locale_partitions(@lang_codes)", false)]
    public void BaseDbFactoryWrapper_IsLikelyReadOrIdempotentSql_BlocksWritableCtesAndLocks(string sql, bool expected)
    {
        Assert.Equal(expected, BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(sql));
    }

    [Fact]
    public void StructuredCommands_SelfClassifyAccessModeDeterministically()
    {
        // Redis
        Assert.Equal(EDbAccessMode.Read, new RedisDbCommand("k", ERedisCommand.Get).AccessMode);
        Assert.Equal(EDbAccessMode.Read, new RedisDbCommand(ERedisCommand.GetMany, ["k1", "k2"]).AccessMode);
        Assert.Equal(EDbAccessMode.Write, new RedisDbCommand("k", ERedisCommand.Set, "v").AccessMode);
        Assert.Equal(EDbAccessMode.Write, new RedisDbCommand("k", ERedisCommand.Set, "v").WithAccessMode(EDbAccessMode.Read).AccessMode);
        Assert.Equal(EDbAccessMode.Write, new RedisDbCommand("k", ERedisCommand.Get).WithAccessMode(EDbAccessMode.Write).AccessMode);

        // ElasticSearch
        Assert.Equal(EDbAccessMode.Read, new ElasticSearchDbCommand(EElasticSearchCommand.Search, "idx").AccessMode);
        Assert.Equal(EDbAccessMode.Write, new ElasticSearchDbCommand(EElasticSearchCommand.Index, "idx", "1", new { }).AccessMode);

        // MongoDB
        Assert.Equal(EDbAccessMode.Read, MongoDbCommand.ForFindMany().AccessMode);
        Assert.Equal(EDbAccessMode.Write, MongoDbCommand.ForInsertOne(new BsonDocument("a", 1)).AccessMode);
        Assert.Equal(EDbAccessMode.Write, MongoDbCommand.ForRunDbCommand(new BsonDocument("ping", 1)).AccessMode);
        Assert.Equal(EDbAccessMode.Read, MongoDbCommand.ForRunDbCommand(new BsonDocument("ping", 1)).WithAccessMode(EDbAccessMode.Read).AccessMode);
        Assert.Equal(EDbAccessMode.Read, MongoDbCommand.ForAggregate([new BsonDocument("$match", new BsonDocument())]).AccessMode);
        Assert.Equal(EDbAccessMode.Write, MongoDbCommand.ForAggregate([new BsonDocument("$merge", "target_col")]).AccessMode);
    }

    [Fact]
    public async Task AddPostgresReadReplicas_DecoratesExistingPrimaryAndPreservesAllInterfaces()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPostgresFactoryWrapper>(
            _ => new PostgresFactoryWrapper("Host=127.0.0.1;Port=5432;Database=primary;Username=u;Password=p", isUseCaching: false));

        services.AddPostgresReadReplicas(opt =>
        {
            opt.AddReplica("Host=127.0.0.1;Port=5433;Database=replica1;Username=u;Password=p", weight: 1, name: "pg-ro-1");
            opt.AddReplica("Host=127.0.0.1;Port=5434;Database=replica2;Username=u;Password=p", weight: 2, name: "pg-ro-2");
            opt.LoadBalancePolicy = EReplicaLoadBalancePolicy.WeightedRoundRobin;
        });

        await using ServiceProvider sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        IPostgresFactoryWrapper wrapper = sp.GetRequiredService<IPostgresFactoryWrapper>();
        IPostgresReadFactoryWrapper readWrapper = sp.GetRequiredService<IPostgresReadFactoryWrapper>();

        Assert.Same(wrapper, readWrapper);
        Assert.IsType<ReadReplicaPostgresFactoryWrapper>(wrapper);
        Assert.IsAssignableFrom<ISagaMergeCapableWrapper>(wrapper);
        Assert.IsAssignableFrom<IActionGenerator>(wrapper);

        ReplicaSlotHealthSnapshot[] health = readWrapper.GetReplicaHealthSnapshot();
        Assert.Equal(2, health.Length);
        Assert.Equal("pg-ro-1", health[0].Name);
        Assert.Equal("pg-ro-2", health[1].Name);
        Assert.All(health, h => Assert.True(h.IsHealthy));
    }

    [Theory]
    [InlineData("EXPLAIN ANALYZE DELETE FROM acc_srv_account", false)]
    [InlineData("EXPLAIN (ANALYZE, BUFFERS) SELECT * FROM acc_srv_account", false)]
    [InlineData("EXPLAIN SELECT * FROM acc_srv_account", true)]
    [InlineData("SELECT * FROM acc_srv_account WHERE id = @id FOR\nUPDATE", false)]
    [InlineData("SELECT * FROM acc_srv_account /* comment */ FOR SHARE", false)]
    [InlineData("SELECT * INTO temp_acc FROM acc_srv_account", false)]
    [InlineData("SELECT nextval ('seq_order_id')", false)]
    [InlineData("SELECT setval ('seq_order_id', 10)", false)]
    [InlineData("MATCH (a:Account {id: $id}) SET a.status = 1 RETURN a", false)]
    [InlineData("MATCH (a:Account {id: $id}) RETURN a", true)]
    [InlineData("SELECT 1; UPDATE acc_srv_account SET status = 0;", false)]
    [InlineData("SELECT ';' AS semi_colon_literal", true)]
    [InlineData("SELECT 'hello '' ; '' world' AS quoted", true)]
    public void BaseDbFactoryWrapper_IsLikelyReadOrIdempotentSql_ExtendedEdgeCases(string sql, bool expected)
    {
        Assert.Equal(expected, BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(sql));
    }

    [Fact]
    public async Task ReadReplicaExecutor_EnteredSlotCapture_DoesNotLeakActiveCountOrUnderflowSlot1()
    {
        // Slot 0 fails with transport IOException; Slot 1 succeeds.
        // RoundRobin picks slot 0 first, then failover picks slot 1.
        var r0 = new FakeExecutorDriverFactory("r0", _ => Task.FromException<INpOnWrapperResult>(new IOException("r0 socket reset")));
        var r1 = new FakeExecutorDriverFactory("r1", _ =>
        {
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult>(res);
        });

        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1)],
            EReplicaLoadBalancePolicy.RoundRobin,
            fallbackToPrimaryOnFailure: true,
            failureThresholdBeforeCircuitOpen: 1);

        await using var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        var cmd = new NpOnDbCommand(EDb.Postgres, "SELECT 1").WithAccessMode(EDbAccessMode.Read);

        INpOnWrapperResult? result = await executor.ExecuteOnReplicaAsync(cmd);

        Assert.NotNull(result);
        Assert.True(result!.Status);
        Assert.Equal(1, r0.ExecuteCalls);
        Assert.Equal(1, r1.ExecuteCalls);
        Assert.Equal(0, primary.PrimaryExecuteCalls);

        // Neither slot may leak ActiveConnections=1 or underflow to -1.
        ReplicaSlotHealthSnapshot[] health = router.GetHealthSnapshot();
        Assert.Equal(0, health[0].ActiveConnections);
        Assert.Equal(0, health[1].ActiveConnections);
        Assert.False(health[0].IsHealthy);
        Assert.True(health[1].IsHealthy);
    }

    [Fact]
    public async Task ReadReplicaExecutor_ExcludedSlotMask_PreventsReselectingFailedReplicaAndNo3x3Amplification()
    {
        // High failure threshold (5) ensures r0 circuit stays closed after 1 failure;
        // excludedSlotMask must prevent r0 from being picked again in the same execution,
        // and each replica must receive at most 1 attempt (no 3x3 retry amplification).
        var r0 = new FakeExecutorDriverFactory("r0", _ => Task.FromException<INpOnWrapperResult>(new IOException("r0 drop")));
        var r1 = new FakeExecutorDriverFactory("r1", _ => Task.FromException<INpOnWrapperResult>(new IOException("r1 drop")));

        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1)],
            EReplicaLoadBalancePolicy.RoundRobin,
            fallbackToPrimaryOnFailure: true,
            failureThresholdBeforeCircuitOpen: 5);

        await using var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        var cmd = new NpOnDbCommand(EDb.Postgres, "SELECT 1").WithAccessMode(EDbAccessMode.Read);

        INpOnWrapperResult? result = await executor.ExecuteOnReplicaAsync(cmd);

        Assert.NotNull(result);
        Assert.True(result!.Status);
        Assert.Equal(1, r0.ExecuteCalls);
        Assert.Equal(1, r1.ExecuteCalls);
        Assert.Equal(1, primary.PrimaryExecuteCalls);
    }

    [Fact]
    public async Task ReadReplicaExecutor_LastReplicaReturnsTransportErrorResult_FallsBackToPrimaryWhenEnabled()
    {
        var r0 = new FakeExecutorDriverFactory("r0", _ =>
        {
            INpOnWrapperResult failed = new NpOnWrapperResult().SetFail(new IOException("broken pipe"));
            return Task.FromResult(failed);
        });
        var r1 = new FakeExecutorDriverFactory("r1", _ =>
        {
            INpOnWrapperResult failed = new NpOnWrapperResult().SetFail(new TimeoutException("read timeout"));
            return Task.FromResult(failed);
        });

        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1), (r1, "r1", 1)],
            EReplicaLoadBalancePolicy.RoundRobin,
            fallbackToPrimaryOnFailure: true,
            failureThresholdBeforeCircuitOpen: 1);

        await using var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        var cmd = new NpOnDbCommand(EDb.Postgres, "SELECT 1").WithAccessMode(EDbAccessMode.Read);

        INpOnWrapperResult? result = await executor.ExecuteOnReplicaAsync(cmd);

        Assert.NotNull(result);
        Assert.True(result!.Status);
        Assert.Equal(1, r0.ExecuteCalls);
        Assert.Equal(1, r1.ExecuteCalls);
        Assert.Equal(1, primary.PrimaryExecuteCalls);
    }

    [Fact]
    public async Task ReadReplicaExecutor_StrictNoPrimaryFallback_ThrowsWhenAllReplicasFailOrDisposed()
    {
        bool returnTransportError = true;
        var r0 = new FakeExecutorDriverFactory("r0", _ =>
        {
            INpOnWrapperResult failed = returnTransportError
                ? new NpOnWrapperResult().SetFail(new IOException("r0 down"))
                : new NpOnWrapperResult().SetFail("non-transport query failure");
            return Task.FromResult(failed);
        });
        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter(
            [(r0, "r0", 1)],
            EReplicaLoadBalancePolicy.RoundRobin,
            fallbackToPrimaryOnFailure: false,
            failureThresholdBeforeCircuitOpen: 1);

        await using var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        var cmd = new NpOnDbCommand(EDb.Postgres, "SELECT 1").WithAccessMode(EDbAccessMode.Read);

        // 1. Last replica returns transport error -> throws underlying IOException (never calls Primary)
        await Assert.ThrowsAsync<IOException>(() => executor.ExecuteOnReplicaAsync(cmd));
        Assert.Equal(0, primary.PrimaryExecuteCalls);

        // 2. Non-transport error result -> returns failed result (never calls Primary)
        returnTransportError = false;
        INpOnWrapperResult? nonTransportRes = await executor.ExecuteOnReplicaAsync(cmd);
        Assert.NotNull(nonTransportRes);
        Assert.False(nonTransportRes!.Status);
        Assert.Equal(0, primary.PrimaryExecuteCalls);

        // 3. When all replicas are disposed -> throws InvalidOperationException (never calls Primary)
        await r0.DisposeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteOnReplicaAsync(cmd));
        Assert.Equal(0, primary.PrimaryExecuteCalls);
    }

    [Fact]
    public async Task ReadReplicaDecorator_ExecuteReadAndQueryRead_BlocksUnspecifiedAndRawDmlFromReplicas()
    {
        var r0 = new FakeExecutorDriverFactory(
            "r0",
            _ =>
            {
                var res = new NpOnWrapperResult();
                res.SetSuccess();
                return Task.FromResult<INpOnWrapperResult>(res);
            },
            _ => Task.FromResult<object>(new List<SampleRowDto> { new() { Source = "replica" } }));

        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter([(r0, "r0", 1)], EReplicaLoadBalancePolicy.RoundRobin);
        var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        await using var decorator = new ReadReplicaPostgresFactoryWrapper(primary, executor);

        // 1. Unspecified ExecuteCommand -> pinned to Primary
        var unspecExec = new NpOnDbExecuteCommand
        {
            CommandText = "SELECT * FROM acc_srv_account",
            ExecType = EExecType.Query,
            AccessMode = EQueryAccessMode.Unspecified
        };
        await decorator.ExecuteReadAsync(unspecExec);
        Assert.Equal(1, primary.PrimaryExecuteCalls);
        Assert.Equal(0, r0.ExecuteCalls);

        // 2. Unspecified raw DML command -> blocked from replicas, pinned to Primary
        var rawDml = new NpOnDbCommand(EDb.Postgres, "DELETE FROM acc_srv_account WHERE id = @id");
        await decorator.ExecuteReadAsync(rawDml);
        await decorator.QueryReadAsync<SampleRowDto>(rawDml);
        await decorator.QueryReadAsync<SampleRowDto>("DELETE FROM acc_srv_account");
        Assert.Equal(2, primary.PrimaryExecuteCalls);
        Assert.Equal(2, primary.PrimaryQueryCalls);
        Assert.Equal(0, r0.ExecuteCalls);
        Assert.Equal(0, r0.QueryCalls);

        // 3. Explicit Read / safe read SQL -> routed to replica
        var explicitRead = new NpOnDbCommand(EDb.Postgres, "SELECT 1").WithAccessMode(EDbAccessMode.Read);
        await decorator.ExecuteReadAsync(explicitRead);
        List<SampleRowDto> rows = await decorator.QueryReadAsync<SampleRowDto>("SELECT * FROM acc_srv_account");
        Assert.Single(rows);
        Assert.Equal("replica", rows[0].Source);
        Assert.Equal(1, r0.ExecuteCalls);
        Assert.Equal(1, r0.QueryCalls);
    }

    private sealed class ConcreteBaseWrapper(IDbDriverFactory factory)
        : BaseDbFactoryWrapper(factory, isUseCaching: false);

    [Fact]
    public async Task DisposeAsync_IsIdempotentOnReadReplicaPostgresFactoryWrapperAndBaseDbFactoryWrapper()
    {
        var r0 = new FakeExecutorDriverFactory("r0", _ =>
        {
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult>(res);
        });
        var primary = new FakePrimaryPostgresWrapper();
        var router = new ReplicaPoolRouter([(r0, "r0", 1)], EReplicaLoadBalancePolicy.RoundRobin);
        var executor = new ReadReplicaExecutor(EDb.Postgres, router, primary);
        var decorator = new ReadReplicaPostgresFactoryWrapper(primary, executor);

        // Repeated DisposeAsync on ReadReplicaPostgresFactoryWrapper is strictly idempotent
        await decorator.DisposeAsync();
        await decorator.DisposeAsync();

        Assert.Equal(1, r0.DisposeCalls);
        Assert.Equal(1, primary.PrimaryDisposeCalls);

        // Repeated DisposeAsync on BaseDbFactoryWrapper does not throw and disposes underlying factory cleanly
        var standaloneFactory = new FakeExecutorDriverFactory("standalone", _ => Task.FromResult<INpOnWrapperResult>(new NpOnWrapperResult()));
        var standaloneWrapper = new ConcreteBaseWrapper(standaloneFactory);
        await standaloneWrapper.DisposeAsync();
        await standaloneWrapper.DisposeAsync();
        Assert.True(standaloneFactory.IsDisposed);
    }
}
