using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.DbFactories.NpOn.GenericDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Connections;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MqttExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.NatsExtCm.Connections;
using Common.Infrastructures.NpOn.Neo4JExtCm.Connections;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.RedisExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public class UnifiedDriverPoolAndGatewayTests(ITestOutputHelper output)
{
    #region Named Constants (No Magic Numbers)

    private const int ZeroCount = 0;
    private const int SingleCount = 1;
    private const int ExpectedRetryAttemptTotal = 2;
    private const int ExpectedAllDriversCount = 15;
    private const int ExpectedValidDbContractCount = 16;

    // Gateway connection string hardening defaults
    private const int DefaultKeepaliveSeconds = 15;
    private const int DefaultIdleLifetimeSeconds = 45;
    private const int DefaultPruningIntervalSeconds = 10;
    private const int DefaultMaxLifetimeSeconds = 300;
    private const int DefaultConnectTimeoutSeconds = 5;
    private const int DefaultMssqlRetryCount = 2;
    private const int DefaultMssqlRetryIntervalSeconds = 1;
    private const uint DefaultMySqlIdleTimeoutSeconds = 45;
    private const uint DefaultMySqlLifeTimeSeconds = 300;
    private const uint DefaultMySqlKeepaliveSeconds = 15;
    private const uint DefaultMySqlConnectTimeoutSeconds = 5;

    // Caller override test values
    private const int CustomKeepaliveSeconds = 27;
    private const int CustomIdleLifetimeSeconds = 90;
    private const int CustomPruningIntervalSeconds = 17;
    private const int CustomMaxLifetimeSeconds = 600;
    private const int CustomConnectTimeoutSeconds = 12;
    private const int CustomCommandTimeoutSeconds = 120;
    private const int CustomMssqlRetryCount = 4;
    private const int CustomMssqlRetryIntervalSeconds = 3;
    private const uint CustomMySqlIdleTimeoutSeconds = 88;
    private const uint CustomMySqlLifeTimeSeconds = 720;
    private const uint CustomMySqlKeepaliveSeconds = 33;
    private const uint CustomMySqlConnectTimeoutSeconds = 14;
    private const uint CustomMySqlCommandTimeoutSeconds = 120;

    // Oversubscription & recovery bounds
    private const int SmallPoolSize = 4;
    private const int MediumPoolSize = 5;
    private const int LargePoolSize = 25;
    private const int ConcurrencyFifty = 50;
    private const int ConcurrencyHundred = 100;
    private const int MaxOversubscriptionElapsedMs = 2000;
    private const int MaxRealDriverOversubscriptionElapsedMs = 5000;
    private const int ImmediateRecoveryThresholdMs = 150;
    private const int SimulatedAsyncWorkDelayMs = 1;
    private const int DoubleReleaseProbeTimeoutMs = 150;
    private const int IdleLifetimeThresholdSeconds = 10;
    private const int MaxLifetimeThresholdSeconds = 60;
    private const int BackdateIdleSeconds = 30;
    private const int BackdateMaxLifetimeSeconds = 120;
    private const int DefaultSessionTimeoutSeconds = 30;
    private const int RealDriverRowIdOne = 1;
    private const int RealDriverRowIdTwo = 2;
    private const int RealDriverExpectedRowCount = 2;
    private const int DuckDbMemoryExpectedId = 42;
    private const int SqliteBusyTimeoutMs = 5000;
    private const int SqliteCacheSizeKb = 4096;
    private const int ResetRaceIterations = 250;
    private const int GetVsResetRaceIterations = 600;
    private const int ConcurrentResetAndDisposeRaceIterations = 500;
    private const int SingletonInvalidSessionRaceIterations = 1000;
    private const int BoundedSelfCreateDisposeRaceIterations = 200;
    private const int AsyncDisconnectDelayMs = 5;
    private const int ResetRaceBarrierParticipants = 2;
    private const int ThreeWayRaceBarrierParticipants = 3;
    private const int ResetRacePoolSize = 2;
    private const int ThreeWayRacePoolSize = 3;
    private const int PreResetIdleSeedCount = 2;
    private const int DisposedFactorySessionTimeoutSeconds = 10;
    private const int DisposedFactoryFailFastMaxMs = 500;
    private const int ResolvePoolStrategyRaceIterations = 350;
    private const int PostDisposePoolStrategyProbeCount = 20;
    private const int PoolStrategyTornReadDurationMs = 2000;
    private const int PoolStrategyTornReadMinResetIterations = 5000;
    private const int PoolStrategyTornReadReaderCount = 2;

    #endregion

    #region 1a. All 15 Drivers PoolStrategy Matrix

    [Fact]
    public async Task All15Drivers_EnumAndConcretePreferredPoolStrategy_ShouldMatchExactMatrix()
    {
        var matrix = new (EDb DbType, EDbPoolStrategy ExpectedStrategy, Func<NpOnDbDriver> CreateDriver)[]
        {
            // 5 NativeDriverPool drivers
            (EDb.Postgres, EDbPoolStrategy.NativeDriverPool, () =>
                new PostgresDriver(new PostgresConnectOption()
                    .SetConnectionString("Host=127.0.0.1;Port=5432;Database=test;Username=u;Password=p"))),
            (EDb.YugaBytePg, EDbPoolStrategy.NativeDriverPool, () =>
                new YugaByteDriver(new YugaByteConnectOption()
                    .SetConnectionString("Host=127.0.0.1;Port=5433;Database=yugabyte;Username=yugabyte;Password=yugabyte"))),
            (EDb.Mssql, EDbPoolStrategy.NativeDriverPool, () =>
                new MssqlDriver(new MssqlConnectOption()
                    .SetConnectionString("Server=127.0.0.1,1433;Database=test;User Id=sa;Password=TestPassword1!;"))),
            (EDb.MySql, EDbPoolStrategy.NativeDriverPool, () =>
                new MySqlDriver(new MySqlConnectOption()
                    .SetConnectionString("Server=127.0.0.1;Port=3306;Database=test;Uid=root;Pwd=test;"))),
            (EDb.ClickHouse, EDbPoolStrategy.NativeDriverPool, () =>
                new ClickHouseDriver(new ClickHouseConnectOption()
                    .SetConnectionString("Host=127.0.0.1;Port=8123;Database=default;Username=default;"))),

            // 8 MultiplexedSingleton drivers
            (EDb.Cassandra, EDbPoolStrategy.MultiplexedSingleton, () =>
            {
                var opt = new CassandraConnectOption();
                opt.SetConnectionString("127.0.0.1").SetKeyspace("test_ks");
                return new CassandraDriver(opt);
            }),
            (EDb.MongoDb, EDbPoolStrategy.MultiplexedSingleton, () =>
            {
                var opt = new MongoNpOnDbConnectOption();
                opt.SetConnectionString("mongodb://127.0.0.1:27017").SetDatabaseName("test_db");
                return new MongoDbDriver(opt);
            }),
            (EDb.Redis, EDbPoolStrategy.MultiplexedSingleton, () =>
                new RedisDriver(new RedisConnectOption().SetConnectionString("127.0.0.1:6379"))),
            (EDb.ElasticSearch, EDbPoolStrategy.MultiplexedSingleton, () =>
                new ElasticSearchDriver(new ElasticSearchConnectOption().SetConnectionString("http://127.0.0.1:9200"))),
            (EDb.Neo4J, EDbPoolStrategy.MultiplexedSingleton, () =>
                new Neo4JDriver(new Neo4JConnectOption().SetConnectionString("bolt://127.0.0.1:7687"))),
            (EDb.MinIo, EDbPoolStrategy.MultiplexedSingleton, () =>
                new MinIoDriver(new MinIoConnectOptions()
                    .SetEndpoint("127.0.0.1:9000")
                    .SetCredentials("access", "secret")
                    .SetUseSsl(false))),
            (EDb.Mqtt, EDbPoolStrategy.MultiplexedSingleton, () =>
                new MqttDriver(new MqttConnectOptions().SetBroker("127.0.0.1"))),
            (EDb.Nats, EDbPoolStrategy.MultiplexedSingleton, () =>
                new NatsDriver(new NatsConnectOptions().SetUrl("nats://127.0.0.1:4222"))),

            // 2 BoundedFactoryPool drivers
            (EDb.Sqlite, EDbPoolStrategy.BoundedFactoryPool, () =>
                new SqliteDriver(new SqliteConnectOptions().SetConnectionString("Data Source=:memory:"))),
            (EDb.DuckDb, EDbPoolStrategy.BoundedFactoryPool, () =>
                new DuckDbDriver(new DuckDbConnectOptions().SetConnectionString("DataSource=:memory:"))),
        };

        Assert.Equal(ExpectedAllDriversCount, matrix.Length);

        foreach (var (dbType, expectedStrategy, createDriver) in matrix)
        {
            Assert.Equal(expectedStrategy, dbType.GetPoolStrategy());

            await using var driver = createDriver();
            Assert.Equal(expectedStrategy, driver.PreferredPoolStrategy);
            Assert.False(driver.IsValidSession);
        }

        // Additional enum-level pool strategy mappings
        Assert.Equal(EDbPoolStrategy.MultiplexedSingleton, EDb.ScyllaDb.GetPoolStrategy());
        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, EDb.ZeroMqRunAsDbFlow.GetPoolStrategy());
        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, EDb.Unknown.GetPoolStrategy());

        output.WriteLine($"[PASS] Verified PoolStrategy matrix for all {matrix.Length} concrete drivers + ScyllaDb/ZeroMq/Unknown.");
    }

    #endregion

    #region 1b. Gateway Connection String Hardening

    [Fact]
    public void PostgresDriver_HardenConnectionString_ShouldInjectDefaultsAndPreserveCallerOverrides()
    {
        // 1. Minimal connection string -> inject Gateway-safe defaults, leave CommandTimeout untouched
        const string minimalRaw = "Host=127.0.0.1;Port=5432;Username=postgres;Password=secret;Database=account";
        string hardened = PostgresDriver.HardenConnectionString(minimalRaw);
        var builder = new NpgsqlConnectionStringBuilder(hardened);

        Assert.True(builder.Pooling);
        Assert.Equal(DefaultKeepaliveSeconds, builder.KeepAlive);
        Assert.Equal(DefaultIdleLifetimeSeconds, builder.ConnectionIdleLifetime);
        Assert.Equal(DefaultPruningIntervalSeconds, builder.ConnectionPruningInterval);
        Assert.Equal(DefaultMaxLifetimeSeconds, builder.ConnectionLifetime);
        Assert.Equal(DefaultConnectTimeoutSeconds, builder.Timeout);
        Assert.DoesNotContain("Command Timeout", hardened, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CommandTimeout", hardened, StringComparison.OrdinalIgnoreCase);

        // 2. Caller-provided overrides -> NEVER overwritten, CommandTimeout preserved verbatim
        string customRaw =
            $"Host=127.0.0.1;Port=5432;Username=postgres;Password=secret;Database=account;" +
            $"Pooling=false;Keepalive={CustomKeepaliveSeconds};" +
            $"Connection Idle Lifetime={CustomIdleLifetimeSeconds};" +
            $"Connection Pruning Interval={CustomPruningIntervalSeconds};" +
            $"Connection Lifetime={CustomMaxLifetimeSeconds};" +
            $"Timeout={CustomConnectTimeoutSeconds};Command Timeout={CustomCommandTimeoutSeconds}";
        string customHardened = PostgresDriver.HardenConnectionString(customRaw);
        var customBuilder = new NpgsqlConnectionStringBuilder(customHardened);

        Assert.False(customBuilder.Pooling);
        Assert.Equal(CustomKeepaliveSeconds, customBuilder.KeepAlive);
        Assert.Equal(CustomIdleLifetimeSeconds, customBuilder.ConnectionIdleLifetime);
        Assert.Equal(CustomPruningIntervalSeconds, customBuilder.ConnectionPruningInterval);
        Assert.Equal(CustomMaxLifetimeSeconds, customBuilder.ConnectionLifetime);
        Assert.Equal(CustomConnectTimeoutSeconds, customBuilder.Timeout);
        Assert.Equal(CustomCommandTimeoutSeconds, customBuilder.CommandTimeout);

        // 3. Whitespace/empty guard
        Assert.Equal(string.Empty, PostgresDriver.HardenConnectionString(string.Empty));
        Assert.Equal("   ", PostgresDriver.HardenConnectionString("   "));
    }

    [Fact]
    public void YugaByteDriver_HardenConnectionString_ShouldInjectDefaultsAndPreserveCallerOverrides()
    {
        const string minimalRaw = "Host=127.0.0.1;Port=5433;Username=yugabyte;Password=yugabyte;Database=yugabyte";
        string hardened = YugaByteDriver.HardenConnectionString(minimalRaw);
        var builder = new NpgsqlConnectionStringBuilder(hardened);

        Assert.True(builder.Pooling);
        Assert.Equal(DefaultKeepaliveSeconds, builder.KeepAlive);
        Assert.Equal(DefaultIdleLifetimeSeconds, builder.ConnectionIdleLifetime);
        Assert.Equal(DefaultPruningIntervalSeconds, builder.ConnectionPruningInterval);
        Assert.Equal(DefaultMaxLifetimeSeconds, builder.ConnectionLifetime);
        Assert.Equal(DefaultConnectTimeoutSeconds, builder.Timeout);
        Assert.DoesNotContain("Command Timeout", hardened, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CommandTimeout", hardened, StringComparison.OrdinalIgnoreCase);

        string customRaw =
            $"Host=127.0.0.1;Port=5433;Username=yugabyte;Password=yugabyte;Database=yugabyte;" +
            $"Pooling=false;Keepalive={CustomKeepaliveSeconds};" +
            $"ConnectionIdleLifetime={CustomIdleLifetimeSeconds};" +
            $"ConnectionPruningInterval={CustomPruningIntervalSeconds};" +
            $"ConnectionLifetime={CustomMaxLifetimeSeconds};" +
            $"Timeout={CustomConnectTimeoutSeconds};CommandTimeout={CustomCommandTimeoutSeconds}";
        string customHardened = YugaByteDriver.HardenConnectionString(customRaw);
        var customBuilder = new NpgsqlConnectionStringBuilder(customHardened);

        Assert.False(customBuilder.Pooling);
        Assert.Equal(CustomKeepaliveSeconds, customBuilder.KeepAlive);
        Assert.Equal(CustomIdleLifetimeSeconds, customBuilder.ConnectionIdleLifetime);
        Assert.Equal(CustomPruningIntervalSeconds, customBuilder.ConnectionPruningInterval);
        Assert.Equal(CustomMaxLifetimeSeconds, customBuilder.ConnectionLifetime);
        Assert.Equal(CustomConnectTimeoutSeconds, customBuilder.Timeout);
        Assert.Equal(CustomCommandTimeoutSeconds, customBuilder.CommandTimeout);

        Assert.Equal(string.Empty, YugaByteDriver.HardenConnectionString(string.Empty));
    }

    [Fact]
    public void MssqlDriver_HardenConnectionString_ShouldInjectDefaultsAndPreserveCallerOverrides()
    {
        const string minimalRaw = "Server=127.0.0.1,1433;Database=account;User Id=sa;Password=StrongPassword1!;";
        string hardened = MssqlDriver.HardenConnectionString(minimalRaw);
        var builder = new SqlConnectionStringBuilder(hardened);

        Assert.True(builder.Pooling);
        Assert.Equal(DefaultConnectTimeoutSeconds, builder.ConnectTimeout);
        Assert.Equal(DefaultMssqlRetryCount, builder.ConnectRetryCount);
        Assert.Equal(DefaultMssqlRetryIntervalSeconds, builder.ConnectRetryInterval);
        Assert.DoesNotContain("Command Timeout", hardened, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CommandTimeout", hardened, StringComparison.OrdinalIgnoreCase);

        string customRaw =
            $"Server=127.0.0.1,1433;Database=account;User Id=sa;Password=StrongPassword1!;" +
            $"Pooling=false;Connect Timeout={CustomConnectTimeoutSeconds};" +
            $"ConnectRetryCount={CustomMssqlRetryCount};ConnectRetryInterval={CustomMssqlRetryIntervalSeconds};" +
            $"Command Timeout={CustomCommandTimeoutSeconds};";
        string customHardened = MssqlDriver.HardenConnectionString(customRaw);
        var customBuilder = new SqlConnectionStringBuilder(customHardened);

        Assert.False(customBuilder.Pooling);
        Assert.Equal(CustomConnectTimeoutSeconds, customBuilder.ConnectTimeout);
        Assert.Equal(CustomMssqlRetryCount, customBuilder.ConnectRetryCount);
        Assert.Equal(CustomMssqlRetryIntervalSeconds, customBuilder.ConnectRetryInterval);
        Assert.Equal(CustomCommandTimeoutSeconds, customBuilder.CommandTimeout);

        Assert.Equal(string.Empty, MssqlDriver.HardenConnectionString(string.Empty));
    }

    [Fact]
    public void MySqlDriver_HardenConnectionString_ShouldInjectDefaultsAndPreserveCallerOverrides()
    {
        const string minimalRaw = "Server=127.0.0.1;Port=3306;Database=account;Uid=root;Pwd=secret;";
        string hardened = MySqlDriver.HardenConnectionString(minimalRaw);
        var builder = new MySqlConnectionStringBuilder(hardened);

        Assert.True(builder.Pooling);
        Assert.Equal(DefaultMySqlIdleTimeoutSeconds, builder.ConnectionIdleTimeout);
        Assert.Equal(DefaultMySqlLifeTimeSeconds, builder.ConnectionLifeTime);
        Assert.Equal(DefaultMySqlKeepaliveSeconds, builder.Keepalive);
        Assert.Equal(DefaultMySqlConnectTimeoutSeconds, builder.ConnectionTimeout);
        Assert.DoesNotContain("Default Command Timeout", hardened, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Command Timeout", hardened, StringComparison.OrdinalIgnoreCase);

        string customRaw =
            $"Server=127.0.0.1;Port=3306;Database=account;Uid=root;Pwd=secret;" +
            $"Pooling=false;ConnectionIdleTimeout={CustomMySqlIdleTimeoutSeconds};" +
            $"ConnectionLifeTime={CustomMySqlLifeTimeSeconds};Keepalive={CustomMySqlKeepaliveSeconds};" +
            $"Connection Timeout={CustomMySqlConnectTimeoutSeconds};" +
            $"Default Command Timeout={CustomMySqlCommandTimeoutSeconds};";
        string customHardened = MySqlDriver.HardenConnectionString(customRaw);
        var customBuilder = new MySqlConnectionStringBuilder(customHardened);

        Assert.False(customBuilder.Pooling);
        Assert.Equal(CustomMySqlIdleTimeoutSeconds, customBuilder.ConnectionIdleTimeout);
        Assert.Equal(CustomMySqlLifeTimeSeconds, customBuilder.ConnectionLifeTime);
        Assert.Equal(CustomMySqlKeepaliveSeconds, customBuilder.Keepalive);
        Assert.Equal(CustomMySqlConnectTimeoutSeconds, customBuilder.ConnectionTimeout);
        Assert.Equal(CustomMySqlCommandTimeoutSeconds, customBuilder.DefaultCommandTimeout);

        Assert.Equal(string.Empty, MySqlDriver.HardenConnectionString(string.Empty));
    }

    #endregion

    #region 1c. Oversubscription Stress Tests (All 3 Strategies)

    [Theory]
    [InlineData(ConcurrencyFifty, MediumPoolSize)]
    [InlineData(ConcurrencyFifty, LargePoolSize)]
    [InlineData(ConcurrencyHundred, MediumPoolSize)]
    [InlineData(ConcurrencyHundred, LargePoolSize)]
    public async Task NativeDriverPool_Oversubscription_ShouldCloseOnEveryReleaseWithZeroHoarding(
        int concurrency, int maxPoolSize)
    {
        var metrics = new SyntheticDriverMetrics();
        var option = new SyntheticConnectOption("native-stress");
        var factory = new SyntheticDriverFactory(
            EDb.Postgres,
            option,
            maxPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            metrics,
            asyncWorkDelayMs: SimulatedAsyncWorkDelayMs);
        var wrapper = new TestFactoryWrapper(factory);

        Assert.Equal(EDbPoolStrategy.NativeDriverPool, factory.PoolStrategy);

        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(ZeroCount, concurrency).Select(async idx =>
        {
            if (idx % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var res = await wrapper.ExecuteAsync("SELECT 1", []);
                Assert.NotNull(res);
                Assert.True(res!.Status);
            }
            else
            {
                var rows = await wrapper.QueryAsync<SyntheticQueryRow>("SELECT id, label FROM items");
                Assert.Single(rows);
            }
        }).ToArray();

        await Task.WhenAll(tasks);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < MaxOversubscriptionElapsedMs,
            $"NativeDriverPool oversubscription (c={concurrency}, pool={maxPoolSize}) took {sw.ElapsedMilliseconds}ms >= {MaxOversubscriptionElapsedMs}ms.");
        Assert.Equal(concurrency, metrics.ExecuteCount);
        Assert.Equal(metrics.OpenCount, metrics.CloseCount);
        Assert.Equal(ZeroCount, metrics.ActiveOpenCount);

        output.WriteLine(
            $"[PASS] NativeDriverPool c={concurrency}, maxPool={maxPoolSize}: elapsed={sw.ElapsedMilliseconds}ms, opens={metrics.OpenCount}, closes={metrics.CloseCount}, createdShells={metrics.CreatedCount}.");
        await factory.Reset();
    }

    [Theory]
    [InlineData(ConcurrencyFifty, MediumPoolSize)]
    [InlineData(ConcurrencyFifty, LargePoolSize)]
    [InlineData(ConcurrencyHundred, MediumPoolSize)]
    [InlineData(ConcurrencyHundred, LargePoolSize)]
    public async Task MultiplexedSingleton_Oversubscription_ShouldReuseExactlyOneConnection(
        int concurrency, int maxPoolSize)
    {
        var metrics = new SyntheticDriverMetrics();
        var option = new SyntheticConnectOption("singleton-stress");
        var factory = new SyntheticDriverFactory(
            EDb.Redis,
            option,
            maxPoolSize,
            EDbPoolStrategy.MultiplexedSingleton,
            metrics,
            asyncWorkDelayMs: SimulatedAsyncWorkDelayMs);
        var wrapper = new TestFactoryWrapper(factory);

        Assert.Equal(EDbPoolStrategy.MultiplexedSingleton, factory.PoolStrategy);

        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(ZeroCount, concurrency).Select(async idx =>
        {
            if (idx % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var res = await wrapper.ExecuteAsync("GET session:active", []);
                Assert.NotNull(res);
                Assert.True(res!.Status);
            }
            else
            {
                var rows = await wrapper.QueryAsync<SyntheticQueryRow>("GET user:profile");
                Assert.Single(rows);
            }
        }).ToArray();

        await Task.WhenAll(tasks);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < MaxOversubscriptionElapsedMs,
            $"MultiplexedSingleton oversubscription (c={concurrency}, pool={maxPoolSize}) took {sw.ElapsedMilliseconds}ms >= {MaxOversubscriptionElapsedMs}ms.");
        Assert.Equal(concurrency, metrics.ExecuteCount);
        Assert.Equal(SingleCount, metrics.OpenCount);
        Assert.Equal(SingleCount, metrics.OpenedDriverIds.Count);
        Assert.Equal(SingleCount, factory.GetAliveConnectionNumbers);
        Assert.Equal(ZeroCount, metrics.CloseCount);

        output.WriteLine(
            $"[PASS] MultiplexedSingleton c={concurrency}, maxPool={maxPoolSize}: elapsed={sw.ElapsedMilliseconds}ms, opens={metrics.OpenCount}, distinctDrivers={metrics.OpenedDriverIds.Count}.");
        await factory.Reset();
    }

    [Theory]
    [InlineData(ConcurrencyFifty, MediumPoolSize)]
    [InlineData(ConcurrencyFifty, LargePoolSize)]
    [InlineData(ConcurrencyHundred, MediumPoolSize)]
    [InlineData(ConcurrencyHundred, LargePoolSize)]
    public async Task BoundedFactoryPool_Oversubscription_ShouldEnforceHardCapAndZeroSemaphoreLeak(
        int concurrency, int maxPoolSize)
    {
        var metrics = new SyntheticDriverMetrics();
        var option = new SyntheticConnectOption("bounded-stress");
        var factory = new SyntheticDriverFactory(
            EDb.Sqlite,
            option,
            maxPoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            metrics,
            asyncWorkDelayMs: SimulatedAsyncWorkDelayMs);
        var wrapper = new TestFactoryWrapper(factory);

        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, factory.PoolStrategy);

        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(ZeroCount, concurrency).Select(async idx =>
        {
            if (idx % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var res = await wrapper.ExecuteAsync("SELECT 1", []);
                Assert.NotNull(res);
                Assert.True(res!.Status);
            }
            else
            {
                var rows = await wrapper.QueryAsync<SyntheticQueryRow>("SELECT id, label FROM edge_metrics");
                Assert.Single(rows);
            }
        }).ToArray();

        await Task.WhenAll(tasks);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < MaxOversubscriptionElapsedMs,
            $"BoundedFactoryPool oversubscription (c={concurrency}, pool={maxPoolSize}) took {sw.ElapsedMilliseconds}ms >= {MaxOversubscriptionElapsedMs}ms.");
        Assert.Equal(concurrency, metrics.ExecuteCount);
        Assert.True(metrics.MaxObservedConcurrentExecutes <= maxPoolSize,
            $"Max concurrent executions ({metrics.MaxObservedConcurrentExecutes}) exceeded maxPoolSize ({maxPoolSize}).");
        Assert.True(metrics.MaxObservedActiveOpenCount <= maxPoolSize,
            $"Max active open connections ({metrics.MaxObservedActiveOpenCount}) exceeded maxPoolSize ({maxPoolSize}).");

        // Double-release idempotency guard: releasing the same connection twice MUST NOT leak extra semaphore permits.
        var leased = new List<NpOnDbConnection>(maxPoolSize);
        for (int i = ZeroCount; i < maxPoolSize; i++)
        {
            var conn = await factory.GetConnectionAsync(CancellationToken.None);
            Assert.NotNull(conn);
            leased.Add(conn!);
        }

        // Release first connection TWICE, then re-acquire once; pool must remain strictly saturated at maxPoolSize.
        await factory.ReleaseConnectionAsync(leased[ZeroCount]);
        await factory.ReleaseConnectionAsync(leased[ZeroCount]);
        var reacquired = await factory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(reacquired);
        leased[ZeroCount] = reacquired!;

        using var probeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(DoubleReleaseProbeTimeoutMs));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await factory.GetConnectionAsync(probeCts.Token));

        foreach (var conn in leased)
        {
            await factory.ReleaseConnectionAsync(conn);
        }

        output.WriteLine(
            $"[PASS] BoundedFactoryPool c={concurrency}, maxPool={maxPoolSize}: elapsed={sw.ElapsedMilliseconds}ms, maxConcurrent={metrics.MaxObservedConcurrentExecutes}, doubleReleaseSafe=true.");
        await factory.Reset();
    }

    [Fact]
    public async Task BoundedFactoryPool_ConcurrentReleaseVsReset_ShouldNeverReturnStalePreResetConnections()
    {
        var metrics = new SyntheticDriverMetrics();
        var factory = new SyntheticDriverFactory(
            EDb.Sqlite,
            new SyntheticConnectOption("reset-race"),
            ResetRacePoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            metrics);

        for (int iteration = ZeroCount; iteration < ResetRaceIterations; iteration++)
        {
            var preResetConn = await factory.GetConnectionAsync(CancellationToken.None);
            Assert.NotNull(preResetConn);
            var preResetDriver = Assert.IsType<SyntheticPoolDriver>(preResetConn!.Driver);
            int preResetDriverId = preResetDriver.DriverId;

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var releaseTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await factory.ReleaseConnectionAsync(preResetConn);
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await factory.Reset(false);
            });

            await Task.WhenAll(releaseTask, resetTask);

            var postResetConn = await factory.GetConnectionAsync(CancellationToken.None);
            Assert.NotNull(postResetConn);
            var postResetDriver = Assert.IsType<SyntheticPoolDriver>(postResetConn!.Driver);

            Assert.False(ReferenceEquals(preResetConn, postResetConn),
                $"Iteration {iteration}: post-Reset GetConnectionAsync returned stale pre-Reset connection object.");
            Assert.NotEqual(preResetDriverId, postResetDriver.DriverId);
            Assert.False(preResetDriver.IsValidSession,
                $"Iteration {iteration}: pre-Reset driver #{preResetDriverId} remained open after concurrent Release+Reset.");
            Assert.True(postResetDriver.IsValidSession);

            await factory.ReleaseConnectionAsync(postResetConn);
        }

        await factory.Reset();
        output.WriteLine(
            $"[PASS] BoundedFactoryPool concurrent ReleaseConnectionAsync vs Reset verified across {ResetRaceIterations} Barrier(2) iterations with 0 stale connections.");
    }

    [Fact]
    public async Task BoundedFactoryPool_ConcurrentGetVsReset_WithIdleConnections_ShouldNeverLeakPreResetConnections()
    {
        // Part 1: 2-way Barrier(2) race between GetConnectionAsync() and Reset(false) with >= 2 pre-existing idle connections
        // and async-yielding DisconnectAsync (mirrors SqliteDriver/DuckDbDriver async close).
        var twoWayMetrics = new SyntheticDriverMetrics();
        var twoWayFactory = new SyntheticDriverFactory(
            EDb.Sqlite,
            new SyntheticConnectOption("get-vs-reset-2way"),
            ResetRacePoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            twoWayMetrics,
            asyncYieldOnDisconnect: true);

        for (int iteration = ZeroCount; iteration < GetVsResetRaceIterations; iteration++)
        {
            var preResetConnections = new List<NpOnDbConnection>(PreResetIdleSeedCount);
            var preResetDrivers = new List<SyntheticPoolDriver>(PreResetIdleSeedCount);
            var preResetDriverIds = new HashSet<int>();

            for (int i = ZeroCount; i < PreResetIdleSeedCount; i++)
            {
                var conn = await twoWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(conn);
                var drv = Assert.IsType<SyntheticPoolDriver>(conn!.Driver);
                preResetConnections.Add(conn);
                preResetDrivers.Add(drv);
                preResetDriverIds.Add(drv.DriverId);
            }

            foreach (var conn in preResetConnections)
            {
                await twoWayFactory.ReleaseConnectionAsync(conn);
            }

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                return await twoWayFactory.GetConnectionAsync(CancellationToken.None);
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await twoWayFactory.Reset(false);
            });

            await Task.WhenAll(getTask, resetTask);

            var racedConn = await getTask;
            if (racedConn != null)
            {
                await twoWayFactory.ReleaseConnectionAsync(racedConn);
            }

            // Acquire full pool capacity from post-Reset pool: 0 pre-Reset drivers may appear or remain open.
            var postResetBatch = new List<NpOnDbConnection>(ResetRacePoolSize);
            var postResetDriverIds = new HashSet<int>();
            for (int i = ZeroCount; i < ResetRacePoolSize; i++)
            {
                var postConn = await twoWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(postConn);
                var postDrv = Assert.IsType<SyntheticPoolDriver>(postConn!.Driver);
                Assert.DoesNotContain(postDrv.DriverId, preResetDriverIds);
                Assert.True(postDrv.IsValidSession);
                postResetBatch.Add(postConn);
                postResetDriverIds.Add(postDrv.DriverId);
            }

            foreach (var preDrv in preResetDrivers)
            {
                Assert.False(preDrv.IsValidSession,
                    $"2-way iteration {iteration}: pre-Reset driver #{preDrv.DriverId} remained open after Reset+Release.");
            }

            foreach (var postConn in postResetBatch)
            {
                await twoWayFactory.ReleaseConnectionAsync(postConn);
            }

            // Re-acquire to confirm 0 healthy post-Reset connections were erroneously evicted.
            var reacquiredBatch = new List<NpOnDbConnection>(ResetRacePoolSize);
            for (int i = ZeroCount; i < ResetRacePoolSize; i++)
            {
                var reacquired = await twoWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(reacquired);
                var reDrv = Assert.IsType<SyntheticPoolDriver>(reacquired!.Driver);
                Assert.Contains(reDrv.DriverId, postResetDriverIds);
                Assert.True(reDrv.IsValidSession);
                reacquiredBatch.Add(reacquired);
            }

            foreach (var postConn in reacquiredBatch)
            {
                await twoWayFactory.ReleaseConnectionAsync(postConn);
            }
        }

        await twoWayFactory.Reset();

        // Part 2: 3-way Barrier(3) race between GetConnectionAsync(), ReleaseConnectionAsync(inFlight), and Reset(false)
        // with >= 2 pre-existing idle connections + 1 checked-out in-flight connection and async-yielding DisconnectAsync.
        var threeWayMetrics = new SyntheticDriverMetrics();
        var threeWayFactory = new SyntheticDriverFactory(
            EDb.Sqlite,
            new SyntheticConnectOption("get-release-reset-3way"),
            ThreeWayRacePoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            threeWayMetrics,
            asyncYieldOnDisconnect: true);

        for (int iteration = ZeroCount; iteration < GetVsResetRaceIterations; iteration++)
        {
            var preResetConnections = new List<NpOnDbConnection>(ThreeWayRacePoolSize);
            var preResetDrivers = new List<SyntheticPoolDriver>(ThreeWayRacePoolSize);
            var preResetDriverIds = new HashSet<int>();

            for (int i = ZeroCount; i < ThreeWayRacePoolSize; i++)
            {
                var conn = await threeWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(conn);
                var drv = Assert.IsType<SyntheticPoolDriver>(conn!.Driver);
                preResetConnections.Add(conn);
                preResetDrivers.Add(drv);
                preResetDriverIds.Add(drv.DriverId);
            }

            // Release PreResetIdleSeedCount (2) connections into IdleConnections and keep 1 checked-out for Release race.
            for (int i = ZeroCount; i < PreResetIdleSeedCount; i++)
            {
                await threeWayFactory.ReleaseConnectionAsync(preResetConnections[i]);
            }

            var inFlightConn = preResetConnections[PreResetIdleSeedCount];

            using var barrier = new Barrier(ThreeWayRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                return await threeWayFactory.GetConnectionAsync(CancellationToken.None);
            });
            var releaseTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await threeWayFactory.ReleaseConnectionAsync(inFlightConn);
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await threeWayFactory.Reset(false);
            });

            await Task.WhenAll(getTask, releaseTask, resetTask);

            var racedConn = await getTask;
            if (racedConn != null)
            {
                await threeWayFactory.ReleaseConnectionAsync(racedConn);
            }

            var postResetBatch = new List<NpOnDbConnection>(ThreeWayRacePoolSize);
            var postResetDriverIds = new HashSet<int>();
            for (int i = ZeroCount; i < ThreeWayRacePoolSize; i++)
            {
                var postConn = await threeWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(postConn);
                var postDrv = Assert.IsType<SyntheticPoolDriver>(postConn!.Driver);
                Assert.DoesNotContain(postDrv.DriverId, preResetDriverIds);
                Assert.True(postDrv.IsValidSession);
                postResetBatch.Add(postConn);
                postResetDriverIds.Add(postDrv.DriverId);
            }

            foreach (var preDrv in preResetDrivers)
            {
                Assert.False(preDrv.IsValidSession,
                    $"3-way iteration {iteration}: pre-Reset driver #{preDrv.DriverId} remained open after 3-way Reset race.");
            }

            foreach (var postConn in postResetBatch)
            {
                await threeWayFactory.ReleaseConnectionAsync(postConn);
            }

            // Verify 0 healthy post-Reset connections were erroneously evicted by a delayed pre-Reset drain.
            var reacquiredBatch = new List<NpOnDbConnection>(ThreeWayRacePoolSize);
            for (int i = ZeroCount; i < ThreeWayRacePoolSize; i++)
            {
                var reacquired = await threeWayFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(reacquired);
                var reDrv = Assert.IsType<SyntheticPoolDriver>(reacquired!.Driver);
                Assert.Contains(reDrv.DriverId, postResetDriverIds);
                Assert.True(reDrv.IsValidSession);
                reacquiredBatch.Add(reacquired);
            }

            foreach (var postConn in reacquiredBatch)
            {
                await threeWayFactory.ReleaseConnectionAsync(postConn);
            }
        }

        await threeWayFactory.Reset();
        output.WriteLine(
            $"[PASS] BoundedFactoryPool concurrent Get+Reset ({GetVsResetRaceIterations} Barrier(2)) and Get+Release+Reset ({GetVsResetRaceIterations} Barrier(3)) verified with 0 pre-Reset leaks and 0 post-Reset evictions.");
    }

    [Fact]
    public async Task BoundedFactoryPool_ConcurrentResetVsReset_And_GetResetDispose_ShouldNotThrowCollectionModified()
    {
        var connectionsField = typeof(BaseDbDriverFactory).GetField(
            "_connections",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(connectionsField);

        // Part 1a: >= 500 Barrier(2) iterations racing Reset(false) vs Reset(false) on BoundedFactoryPool (empty + idle-seeded)
        var boundedResetMetrics = new SyntheticDriverMetrics();
        var boundedResetFactory = new SyntheticDriverFactory(
            EDb.Sqlite,
            new SyntheticConnectOption("reset-vs-reset-bounded"),
            ResetRacePoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            boundedResetMetrics,
            asyncYieldOnDisconnect: true);

        var boundedResetExceptions = new ConcurrentQueue<Exception>();
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            if (iteration % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var seeded = await boundedResetFactory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
                await boundedResetFactory.ReleaseConnectionAsync(seeded);
            }

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var resetTask1 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await boundedResetFactory.Reset(false);
                }
                catch (Exception ex)
                {
                    boundedResetExceptions.Enqueue(ex);
                }
            });
            var resetTask2 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await boundedResetFactory.Reset(false);
                }
                catch (Exception ex)
                {
                    boundedResetExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(resetTask1, resetTask2);
        }

        await boundedResetFactory.DisposeAsync();
        Assert.Empty(boundedResetExceptions);
        Assert.Equal(ZeroCount, boundedResetMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, boundedResetMetrics.ActiveOpenCount);

        // Part 1b: >= 500 Barrier(2) iterations racing Reset(false) vs Reset(false) on NativeDriverPool with populated _connections
        var nativeResetMetrics = new SyntheticDriverMetrics();
        var nativeResetFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("reset-vs-reset-native"),
            ResetRacePoolSize,
            EDbPoolStrategy.NativeDriverPool,
            nativeResetMetrics,
            asyncYieldOnDisconnect: true);

        var nativeResetExceptions = new ConcurrentQueue<Exception>();
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var seededList = new List<NpOnDbConnection>(PreResetIdleSeedCount);
            for (int i = ZeroCount; i < PreResetIdleSeedCount; i++)
            {
                var drv = new SyntheticPoolDriver(
                    new SyntheticConnectOption("reset-vs-reset-native-item"),
                    nativeResetMetrics,
                    EDbPoolStrategy.NativeDriverPool,
                    asyncWorkDelayMs: ZeroCount,
                    onExecute: null,
                    asyncYieldOnDisconnect: true);
                var conn = new NpOnDbConnection<SyntheticPoolDriver>(drv);
                await conn.OpenAsync(CancellationToken.None);
                seededList.Add(conn);
            }

            connectionsField!.SetValue(nativeResetFactory, seededList);

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var resetTask1 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await nativeResetFactory.Reset(false);
                }
                catch (Exception ex)
                {
                    nativeResetExceptions.Enqueue(ex);
                }
            });
            var resetTask2 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await nativeResetFactory.Reset(false);
                }
                catch (Exception ex)
                {
                    nativeResetExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(resetTask1, resetTask2);
        }

        await nativeResetFactory.DisposeAsync();
        Assert.Empty(nativeResetExceptions);
        Assert.Equal(ZeroCount, nativeResetMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, nativeResetMetrics.ActiveOpenCount);

        // Part 2: >= 500 Barrier(3) iterations racing GetConnectionAsync() + Reset(false) + DisposeAsync()
        var threeWayMetrics = new SyntheticDriverMetrics();
        var threeWayExceptions = new ConcurrentQueue<Exception>();

        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var factory = new SyntheticDriverFactory(
                EDb.Sqlite,
                new SyntheticConnectOption($"get-reset-dispose-{iteration}"),
                ThreeWayRacePoolSize,
                EDbPoolStrategy.BoundedFactoryPool,
                threeWayMetrics,
                asyncYieldOnDisconnect: true);

            if (iteration % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var seeded = await factory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
                await factory.ReleaseConnectionAsync(seeded);
            }

            using var barrier = new Barrier(ThreeWayRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    var conn = await factory.GetConnectionAsync(CancellationToken.None);
                    if (conn != null)
                    {
                        await factory.ReleaseConnectionAsync(conn);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync wins the race before GetConnectionAsync completes.
                }
                catch (Exception ex)
                {
                    threeWayExceptions.Enqueue(ex);
                }
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.Reset(false);
                }
                catch (Exception ex)
                {
                    threeWayExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    threeWayExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, resetTask, disposeTask);

            // Post-dispose Reset must be a safe no-op and post-dispose Get must throw ObjectDisposedException.
            await factory.Reset(false);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        Assert.Empty(threeWayExceptions);
        Assert.Equal(ZeroCount, threeWayMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, threeWayMetrics.ActiveOpenCount);

        output.WriteLine(
            $"[PASS] Concurrent Reset+Reset ({ConcurrentResetAndDisposeRaceIterations}x2 Barrier(2)) and Get+Reset+DisposeAsync ({ConcurrentResetAndDisposeRaceIterations} Barrier(3)) completed with 0 exceptions, 0 double-disposes, and 0 open drivers.");
    }

    [Fact]
    public async Task NativeDriverPool_ConcurrentGetReleaseVsResetAndDispose_ShouldNotLeakOrAllowPostDisposeGet()
    {
        var metrics = new SyntheticDriverMetrics();
        var unexpectedExceptions = new ConcurrentQueue<Exception>();

        // Part 1: >= 500 Barrier(2) iterations of Get+Release vs DisposeAsync
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var factory = new SyntheticDriverFactory(
                EDb.Postgres,
                new SyntheticConnectOption($"native-get-dispose-{iteration}"),
                ResetRacePoolSize,
                EDbPoolStrategy.NativeDriverPool,
                metrics,
                asyncYieldOnConnect: true,
                asyncYieldOnDisconnect: true);

            if (iteration % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var seeded = await factory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
                await factory.ReleaseConnectionAsync(seeded);
            }

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var getReleaseTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    var conn = await factory.GetConnectionAsync(CancellationToken.None);
                    if (conn != null)
                    {
                        await factory.ReleaseConnectionAsync(conn);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync completes or wins before Get completes.
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getReleaseTask, disposeTask);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        // Part 2: >= 500 Barrier(3) iterations of Get+Release vs Reset(false) vs DisposeAsync
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var factory = new SyntheticDriverFactory(
                EDb.Postgres,
                new SyntheticConnectOption($"native-get-reset-dispose-{iteration}"),
                ThreeWayRacePoolSize,
                EDbPoolStrategy.NativeDriverPool,
                metrics,
                asyncYieldOnConnect: true,
                asyncYieldOnDisconnect: true);

            if (iteration % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var seeded = await factory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
                await factory.ReleaseConnectionAsync(seeded);
            }

            using var barrier = new Barrier(ThreeWayRaceBarrierParticipants);
            var getReleaseTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    var conn = await factory.GetConnectionAsync(CancellationToken.None);
                    if (conn != null)
                    {
                        await factory.ReleaseConnectionAsync(conn);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync wins before Get completes.
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.Reset(false);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getReleaseTask, resetTask, disposeTask);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        Assert.Empty(unexpectedExceptions);
        Assert.Equal(metrics.CreatedCount, metrics.DisposeCount);
        Assert.Equal(ZeroCount, metrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, metrics.ActiveOpenCount);

        output.WriteLine(
            $"[PASS] NativeDriverPool Get+Release vs DisposeAsync ({ConcurrentResetAndDisposeRaceIterations} Barrier(2)) and Get+Release+Reset+DisposeAsync ({ConcurrentResetAndDisposeRaceIterations} Barrier(3)) completed with 0 leaks (created={metrics.CreatedCount}, disposed={metrics.DisposeCount}), 0 double-disposes, and post-dispose ODE enforced.");
    }

    [Fact]
    public async Task MultiplexedSingleton_ConcurrentGetVsResetAndDispose_And_InvalidSessionRace_ShouldNotLeakOrDoubleDispose()
    {
        var unexpectedExceptions = new ConcurrentQueue<Exception>();

        // Part 1: >= 500 Barrier(2) iterations of Get vs DisposeAsync
        var lifecycleMetrics = new SyntheticDriverMetrics();
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var factory = new SyntheticDriverFactory(
                EDb.Redis,
                new SyntheticConnectOption($"singleton-get-dispose-{iteration}"),
                ResetRacePoolSize,
                EDbPoolStrategy.MultiplexedSingleton,
                lifecycleMetrics,
                asyncYieldOnConnect: true,
                asyncYieldOnDisconnect: true);

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    _ = await factory.GetConnectionAsync(CancellationToken.None);
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync wins before Get completes.
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, disposeTask);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        // Part 2: >= 500 Barrier(3) iterations of Get vs Reset(false) vs DisposeAsync
        for (int iteration = ZeroCount; iteration < ConcurrentResetAndDisposeRaceIterations; iteration++)
        {
            var factory = new SyntheticDriverFactory(
                EDb.Redis,
                new SyntheticConnectOption($"singleton-get-reset-dispose-{iteration}"),
                ResetRacePoolSize,
                EDbPoolStrategy.MultiplexedSingleton,
                lifecycleMetrics,
                asyncYieldOnConnect: true,
                asyncYieldOnDisconnect: true);

            if (iteration % ExpectedRetryAttemptTotal == ZeroCount)
            {
                var seeded = await factory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
            }

            using var barrier = new Barrier(ThreeWayRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    _ = await factory.GetConnectionAsync(CancellationToken.None);
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync wins before Get completes.
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.Reset(false);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, resetTask, disposeTask);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        Assert.Equal(lifecycleMetrics.CreatedCount, lifecycleMetrics.DisposeCount);
        Assert.Equal(ZeroCount, lifecycleMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, lifecycleMetrics.ActiveOpenCount);

        // Part 3: >= 1000 iterations of SimulateGatewayDrop() + Barrier(2) Get vs Reset(false)
        var resetRaceMetrics = new SyntheticDriverMetrics();
        var resetRaceFactory = new SyntheticDriverFactory(
            EDb.Redis,
            new SyntheticConnectOption("singleton-invalid-get-vs-reset"),
            ResetRacePoolSize,
            EDbPoolStrategy.MultiplexedSingleton,
            resetRaceMetrics,
            asyncYieldOnConnect: true,
            asyncYieldOnDisconnect: true);

        for (int iteration = ZeroCount; iteration < SingletonInvalidSessionRaceIterations; iteration++)
        {
            var conn = await resetRaceFactory.GetConnectionAsync(CancellationToken.None);
            Assert.NotNull(conn);
            Assert.IsType<SyntheticPoolDriver>(conn!.Driver).SimulateGatewayDrop();

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    _ = await resetRaceFactory.GetConnectionAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var resetTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await resetRaceFactory.Reset(false);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, resetTask);
        }

        await resetRaceFactory.DisposeAsync();
        Assert.Equal(resetRaceMetrics.CreatedCount, resetRaceMetrics.DisposeCount);
        Assert.Equal(ZeroCount, resetRaceMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, resetRaceMetrics.ActiveOpenCount);

        // Part 4: >= 1000 iterations of SimulateGatewayDrop() + Barrier(2) Get vs ReleaseConnectionAsync
        var releaseRaceMetrics = new SyntheticDriverMetrics();
        var releaseRaceFactory = new SyntheticDriverFactory(
            EDb.Redis,
            new SyntheticConnectOption("singleton-invalid-get-vs-release"),
            ResetRacePoolSize,
            EDbPoolStrategy.MultiplexedSingleton,
            releaseRaceMetrics,
            asyncYieldOnConnect: true,
            asyncYieldOnDisconnect: true);

        for (int iteration = ZeroCount; iteration < SingletonInvalidSessionRaceIterations; iteration++)
        {
            var conn = await releaseRaceFactory.GetConnectionAsync(CancellationToken.None);
            Assert.NotNull(conn);
            Assert.IsType<SyntheticPoolDriver>(conn!.Driver).SimulateGatewayDrop();

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    _ = await releaseRaceFactory.GetConnectionAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var releaseTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await releaseRaceFactory.ReleaseConnectionAsync(conn);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, releaseTask);
        }

        await releaseRaceFactory.DisposeAsync();

        Assert.Empty(unexpectedExceptions);
        Assert.Equal(releaseRaceMetrics.CreatedCount, releaseRaceMetrics.DisposeCount);
        Assert.Equal(ZeroCount, releaseRaceMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, releaseRaceMetrics.ActiveOpenCount);

        output.WriteLine(
            $"[PASS] MultiplexedSingleton Get+Dispose/Reset ({ConcurrentResetAndDisposeRaceIterations}x2) and invalid-session Get vs Reset/Release ({SingletonInvalidSessionRaceIterations}x2) completed with 0 leaks, 0 double-disposes, and 0 open drivers.");
    }

    [Fact]
    public async Task BoundedFactoryPool_ConcurrentGetSelfCreateDispose_WithAsyncDisconnectDelay_ShouldDrainAllBeforeDisposeCompletes()
    {
        var unexpectedExceptions = new ConcurrentQueue<Exception>();

        for (int iteration = ZeroCount; iteration < BoundedSelfCreateDisposeRaceIterations; iteration++)
        {
            var metrics = new SyntheticDriverMetrics();
            var factory = new SyntheticDriverFactory(
                EDb.Sqlite,
                new SyntheticConnectOption($"bounded-selfcreate-dispose-{iteration}"),
                ThreeWayRacePoolSize,
                EDbPoolStrategy.BoundedFactoryPool,
                metrics,
                asyncYieldOnDisconnect: true,
                asyncDisconnectDelayMs: AsyncDisconnectDelayMs);

            // Seed idle connections so CreateConnections() triggers async background disconnect/dispose.
            var seededList = new List<NpOnDbConnection>(PreResetIdleSeedCount);
            for (int i = ZeroCount; i < PreResetIdleSeedCount; i++)
            {
                var seeded = await factory.GetConnectionAsync(CancellationToken.None);
                Assert.NotNull(seeded);
                seededList.Add(seeded!);
            }

            foreach (var seeded in seededList)
            {
                await factory.ReleaseConnectionAsync(seeded);
            }

            using var barrier = new Barrier(ThreeWayRaceBarrierParticipants);
            var getTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    var conn = await factory.GetConnectionAsync(CancellationToken.None);
                    if (conn != null)
                    {
                        await factory.ReleaseConnectionAsync(conn);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Expected when DisposeAsync wins before Get completes.
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var selfCreateTask = Task.Run(() =>
            {
                barrier.SignalAndWait();
                try
                {
                    factory.CreateConnections(ThreeWayRacePoolSize);
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(getTask, selfCreateTask, disposeTask);

            // Immediate check (no delay): DisposeAsync must have awaited every tracked background disconnect/dispose.
            Assert.Equal(ZeroCount, metrics.ActiveOpenCount);
            Assert.Equal(ZeroCount, metrics.DoubleDisposeCount);
            Assert.Equal(metrics.CreatedCount, metrics.DisposeCount);

            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await factory.GetConnectionAsync(CancellationToken.None));
        }

        Assert.Empty(unexpectedExceptions);
        output.WriteLine(
            $"[PASS] BoundedFactoryPool Get+CreateConnections+DisposeAsync ({BoundedSelfCreateDisposeRaceIterations} Barrier(3), {AsyncDisconnectDelayMs}ms async disconnect) drained 100% of background disposals before DisposeAsync returned.");
    }

    [Fact]
    public async Task BaseDbFactoryWrapper_DisposedFactory_ShouldFailFastWithObjectDisposedExceptionWithout30sStall()
    {
        var strategies = new (EDb DbType, EDbPoolStrategy Strategy)[]
        {
            (EDb.Postgres, EDbPoolStrategy.NativeDriverPool),
            (EDb.Redis, EDbPoolStrategy.MultiplexedSingleton),
            (EDb.Sqlite, EDbPoolStrategy.BoundedFactoryPool),
        };

        foreach (var (dbType, strategy) in strategies)
        {
            var metrics = new SyntheticDriverMetrics();
            var option = new SyntheticConnectOption($"disposed-wrapper-{strategy}");
            option.SetSessionTimeout(DisposedFactorySessionTimeoutSeconds);

            var factory = new SyntheticDriverFactory(
                dbType,
                option,
                SmallPoolSize,
                strategy,
                metrics);
            var wrapper = new TestFactoryWrapper(factory);

            await factory.DisposeAsync();
            Assert.True(factory.IsDisposed);

            var execSw = Stopwatch.StartNew();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => wrapper.ExecuteAsync("SELECT 1", []));
            execSw.Stop();
            Assert.True(execSw.ElapsedMilliseconds < DisposedFactoryFailFastMaxMs,
                $"ExecuteAsync on disposed {strategy} factory stalled for {execSw.ElapsedMilliseconds}ms (expected < {DisposedFactoryFailFastMaxMs}ms).");

            var querySw = Stopwatch.StartNew();
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                wrapper.QueryAsync<SyntheticQueryRow>("SELECT id, label FROM items"));
            querySw.Stop();
            Assert.True(querySw.ElapsedMilliseconds < DisposedFactoryFailFastMaxMs,
                $"QueryAsync on disposed {strategy} factory stalled for {querySw.ElapsedMilliseconds}ms (expected < {DisposedFactoryFailFastMaxMs}ms).");

            var txSw = Stopwatch.StartNew();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => wrapper.ExecuteWithTransaction([]));
            txSw.Stop();
            Assert.True(txSw.ElapsedMilliseconds < DisposedFactoryFailFastMaxMs,
                $"ExecuteWithTransaction on disposed {strategy} factory stalled for {txSw.ElapsedMilliseconds}ms (expected < {DisposedFactoryFailFastMaxMs}ms).");

            Assert.Equal(ZeroCount, metrics.ExecuteCount);
        }

        // Non-disposed factory with transient driver ObjectDisposedException must still retry and recover.
        var transientMetrics = new SyntheticDriverMetrics();
        var transientInnerFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("transient-ode-retry"),
            SmallPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            transientMetrics);
        var transientFactory = new TransientObjectDisposedDriverFactory(transientInnerFactory);
        var transientWrapper = new TestFactoryWrapper(transientFactory);

        var recovered = await transientWrapper.ExecuteAsync("SELECT 1", []);
        Assert.NotNull(recovered);
        Assert.True(recovered!.Status);
        Assert.Equal(ExpectedRetryAttemptTotal, transientFactory.GetConnectionCallCount);
        await transientInnerFactory.DisposeAsync();

        output.WriteLine(
            $"[PASS] BaseDbFactoryWrapper fails fast with ObjectDisposedException (< {DisposedFactoryFailFastMaxMs}ms) across all 3 pool strategies when disposed, while preserving transient ObjectDisposedException retry when non-disposed.");
    }

    [Fact]
    public async Task ResolvePoolStrategy_ConcurrentAndPostDispose_ShouldNotCreateOrLeaveUnawaitedDisconnects()
    {
        var unexpectedExceptions = new ConcurrentQueue<Exception>();
        var strategies = new (EDb DbType, EDbPoolStrategy Strategy)[]
        {
            (EDb.Sqlite, EDbPoolStrategy.BoundedFactoryPool),
            (EDb.Postgres, EDbPoolStrategy.NativeDriverPool),
            (EDb.Redis, EDbPoolStrategy.MultiplexedSingleton),
        };

        // Part 1: >= 300 Barrier(2) iterations racing PoolStrategy vs DisposeAsync with 5 ms async disconnect.
        for (int iteration = ZeroCount; iteration < ResolvePoolStrategyRaceIterations; iteration++)
        {
            var (dbType, strategy) = strategies[iteration % strategies.Length];
            var metrics = new SyntheticDriverMetrics();
            var factory = new SyntheticDriverFactory(
                dbType,
                new SyntheticConnectOption($"resolve-strategy-race-{iteration}"),
                ResetRacePoolSize,
                strategy,
                metrics,
                asyncYieldOnDisconnect: true,
                asyncDisconnectDelayMs: AsyncDisconnectDelayMs);

            using var barrier = new Barrier(ResetRaceBarrierParticipants);
            var strategyTask = Task.Run(() =>
            {
                barrier.SignalAndWait();
                try
                {
                    _ = factory.PoolStrategy;
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });
            var disposeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await factory.DisposeAsync();
                }
                catch (Exception ex)
                {
                    unexpectedExceptions.Enqueue(ex);
                }
            });

            await Task.WhenAll(strategyTask, disposeTask);

            // Immediate check (no delay): every created shell must have completed DisconnectAsync and DisposeAsyncCore.
            Assert.Equal(metrics.CreatedCount, metrics.DisconnectCompletedCount);
            Assert.Equal(metrics.CreatedCount, metrics.DisposeCount);
            Assert.Equal(ZeroCount, metrics.DoubleDisposeCount);
            Assert.Equal(ZeroCount, metrics.ActiveOpenCount);

            int createdAfterDispose = metrics.CreatedCount;
            _ = factory.PoolStrategy;
            Assert.Equal(createdAfterDispose, metrics.CreatedCount);
            Assert.Equal(metrics.CreatedCount, metrics.DisconnectCompletedCount);
        }

        // Part 2: Post-dispose PoolStrategy access on fresh factories must create 0 drivers.
        for (int i = ZeroCount; i < PostDisposePoolStrategyProbeCount; i++)
        {
            var (dbType, strategy) = strategies[i % strategies.Length];
            var metrics = new SyntheticDriverMetrics();
            var factory = new SyntheticDriverFactory(
                dbType,
                new SyntheticConnectOption($"post-dispose-strategy-{i}"),
                ResetRacePoolSize,
                strategy,
                metrics,
                asyncYieldOnDisconnect: true,
                asyncDisconnectDelayMs: AsyncDisconnectDelayMs);

            await factory.DisposeAsync();
            Assert.Equal(ZeroCount, metrics.CreatedCount);

            _ = factory.PoolStrategy;
            _ = factory.ValidConnections;
            _ = factory.GetConnectionNumbers;

            Assert.Equal(ZeroCount, metrics.CreatedCount);
            Assert.Equal(ZeroCount, metrics.DisconnectCompletedCount);
        }

        // Part 3: Reset() + DisposeAsync() + PoolStrategy (and post-dispose Reset() + PoolStrategy) must create 0 new drivers.
        foreach (var (dbType, strategy) in strategies)
        {
            var metrics = new SyntheticDriverMetrics();
            var factory = new SyntheticDriverFactory(
                dbType,
                new SyntheticConnectOption($"reset-dispose-strategy-{strategy}"),
                ResetRacePoolSize,
                strategy,
                metrics,
                asyncYieldOnDisconnect: true,
                asyncDisconnectDelayMs: AsyncDisconnectDelayMs);

            Assert.Equal(strategy, factory.PoolStrategy);
            await factory.Reset();
            await factory.DisposeAsync();

            int createdBeforePostDispose = metrics.CreatedCount;
            Assert.Equal(createdBeforePostDispose, metrics.DisconnectCompletedCount);
            Assert.Equal(createdBeforePostDispose, metrics.DisposeCount);

            _ = factory.PoolStrategy;
            await factory.Reset();
            _ = factory.PoolStrategy;

            Assert.Equal(createdBeforePostDispose, metrics.CreatedCount);
            Assert.Equal(createdBeforePostDispose, metrics.DisconnectCompletedCount);
        }

        Assert.Empty(unexpectedExceptions);
        output.WriteLine(
            $"[PASS] ResolvePoolStrategy concurrent ({ResolvePoolStrategyRaceIterations} Barrier(2) iterations, {AsyncDisconnectDelayMs}ms disconnect), post-dispose ({PostDisposePoolStrategyProbeCount}x), and Reset+DisposeAsync+PoolStrategy completed with 0 unawaited disconnects and 0 post-dispose drivers.");
    }

    [Fact]
    public async Task ResolvePoolStrategy_ConcurrentReadsVsReset_ShouldNeverTearOrReturnWrongStrategy()
    {
        var targets = new (EDb DbType, EDbPoolStrategy ExpectedStrategy)[]
        {
            (EDb.Redis, EDbPoolStrategy.MultiplexedSingleton),
            (EDb.Postgres, EDbPoolStrategy.NativeDriverPool),
        };

        foreach (var (dbType, expectedStrategy) in targets)
        {
            var metrics = new SyntheticDriverMetrics();
            var factory = new SyntheticDriverFactory(
                dbType,
                new SyntheticConnectOption($"torn-read-{dbType}"),
                ResetRacePoolSize,
                expectedStrategy,
                metrics);

            Assert.Equal(expectedStrategy, factory.PoolStrategy);

            int stop = ZeroCount;
            long tornObservations = ZeroCount;
            long readObservations = ZeroCount;
            long resetIterations = ZeroCount;
            var tornValues = new ConcurrentQueue<EDbPoolStrategy>();
            var unexpectedExceptions = new ConcurrentQueue<Exception>();

            var readers = Enumerable.Range(ZeroCount, PoolStrategyTornReadReaderCount)
                .Select(_ => Task.Run(() =>
                {
                    while (Volatile.Read(ref stop) == ZeroCount)
                    {
                        try
                        {
                            var observed = factory.PoolStrategy;
                            Interlocked.Increment(ref readObservations);
                            if (observed != expectedStrategy)
                            {
                                Interlocked.Increment(ref tornObservations);
                                tornValues.Enqueue(observed);
                            }
                        }
                        catch (Exception ex)
                        {
                            unexpectedExceptions.Enqueue(ex);
                        }
                    }
                }))
                .ToArray();

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < PoolStrategyTornReadDurationMs
                   || resetIterations < PoolStrategyTornReadMinResetIterations)
            {
                await factory.Reset(false);
                resetIterations++;
            }

            Volatile.Write(ref stop, SingleCount);
            await Task.WhenAll(readers);
            await factory.DisposeAsync();

            Assert.Empty(unexpectedExceptions);
            Assert.Equal(ZeroCount, Interlocked.Read(ref tornObservations));
            Assert.Empty(tornValues);
            Assert.True(resetIterations >= PoolStrategyTornReadMinResetIterations);
            Assert.True(Interlocked.Read(ref readObservations) > ZeroCount);
            Assert.Equal(metrics.CreatedCount, metrics.DisposeCount);
            Assert.Equal(ZeroCount, metrics.DoubleDisposeCount);
            Assert.Equal(ZeroCount, metrics.ActiveOpenCount);

            output.WriteLine(
                $"[PASS] {dbType} ({expectedStrategy}) concurrent PoolStrategy reads ({Interlocked.Read(ref readObservations):N0} reads) vs Reset(false) ({resetIterations:N0} resets over {sw.ElapsedMilliseconds} ms) had 0 torn observations.");
        }
    }

    [Fact]
    public async Task ReleaseConnectionAsync_AfterResetWithParametersOrWithDatabaseType_ShouldRouteByActiveLeaseOwnershipWithoutLeaking()
    {
        var checkedOutNativeField = typeof(BaseDbDriverFactory).GetField(
            "_checkedOutNativeConnections",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var checkedOutBoundedField = typeof(BaseDbDriverFactory).GetField(
            "_checkedOutConnections",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var poolGenerationField = typeof(BaseDbDriverFactory).GetField(
            "_poolGeneration",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(checkedOutNativeField);
        Assert.NotNull(checkedOutBoundedField);
        Assert.NotNull(poolGenerationField);

        // 1. NativeDriverPool checkout -> Reset(isResetParameters: true) -> ReleaseConnectionAsync -> DisposeAsync
        var nativeResetMetrics = new SyntheticDriverMetrics();
        var nativeResetFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("bug-t5-22-native-reset-true"),
            SmallPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            nativeResetMetrics,
            followDbTypeStrategy: true);

        var nativeResetConn = await nativeResetFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(nativeResetConn);
        Assert.True(nativeResetConn!.Driver.IsValidSession);

        var nativeResetCheckedOut = Assert.IsAssignableFrom<ICollection>(checkedOutNativeField!.GetValue(nativeResetFactory));
        Assert.Single(nativeResetCheckedOut);

        await nativeResetFactory.Reset(isResetParameters: true);
        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, nativeResetFactory.PoolStrategy);

        await nativeResetFactory.ReleaseConnectionAsync(nativeResetConn);
        Assert.False(nativeResetConn.Driver.IsValidSession);
        Assert.Empty(nativeResetCheckedOut);

        await nativeResetFactory.DisposeAsync();
        Assert.Equal(nativeResetMetrics.CreatedCount, nativeResetMetrics.DisposeCount);
        Assert.Equal(ZeroCount, nativeResetMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, nativeResetMetrics.ActiveOpenCount);

        // 2. NativeDriverPool checkout -> WithDatabaseType(EDb.Redis) -> ReleaseConnectionAsync -> DisposeAsync
        var nativeMutateMetrics = new SyntheticDriverMetrics();
        var nativeMutateFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("bug-t5-22-native-with-redis"),
            SmallPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            nativeMutateMetrics,
            followDbTypeStrategy: true);

        var nativeMutateConn = await nativeMutateFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(nativeMutateConn);
        Assert.True(nativeMutateConn!.Driver.IsValidSession);

        var nativeMutateCheckedOut = Assert.IsAssignableFrom<ICollection>(checkedOutNativeField.GetValue(nativeMutateFactory));
        Assert.Single(nativeMutateCheckedOut);

        nativeMutateFactory.WithDatabaseType(EDb.Redis);
        Assert.Equal(EDbPoolStrategy.MultiplexedSingleton, nativeMutateFactory.PoolStrategy);

        await nativeMutateFactory.ReleaseConnectionAsync(nativeMutateConn);
        Assert.False(nativeMutateConn.Driver.IsValidSession);
        Assert.Empty(nativeMutateCheckedOut);

        await nativeMutateFactory.DisposeAsync();
        Assert.Equal(nativeMutateMetrics.CreatedCount, nativeMutateMetrics.DisposeCount);
        Assert.Equal(ZeroCount, nativeMutateMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, nativeMutateMetrics.ActiveOpenCount);

        // 3. BoundedFactoryPool (synthetic DuckDb) checkout -> WithDatabaseType(EDb.Postgres) -> ReleaseConnectionAsync -> DisposeAsync
        var boundedMutateMetrics = new SyntheticDriverMetrics();
        var boundedMutateFactory = new SyntheticDriverFactory(
            EDb.DuckDb,
            new SyntheticConnectOption("bug-t5-22-bounded-with-postgres"),
            SingleCount,
            EDbPoolStrategy.BoundedFactoryPool,
            boundedMutateMetrics,
            followDbTypeStrategy: true);

        var boundedMutateConn = await boundedMutateFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(boundedMutateConn);
        Assert.True(boundedMutateConn!.Driver.IsValidSession);

        var syntheticLeaseGen = poolGenerationField!.GetValue(boundedMutateFactory);
        Assert.NotNull(syntheticLeaseGen);
        var syntheticSemaphoreProp = syntheticLeaseGen!.GetType().GetProperty(
            "Semaphore",
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(syntheticSemaphoreProp);
        var syntheticLeaseSemaphore = Assert.IsType<SemaphoreSlim>(syntheticSemaphoreProp!.GetValue(syntheticLeaseGen));
        Assert.Equal(ZeroCount, syntheticLeaseSemaphore.CurrentCount);

        boundedMutateFactory.WithDatabaseType(EDb.Postgres);
        Assert.Equal(EDbPoolStrategy.NativeDriverPool, boundedMutateFactory.PoolStrategy);

        await boundedMutateFactory.ReleaseConnectionAsync(boundedMutateConn);
        Assert.False(boundedMutateConn.Driver.IsValidSession);
        Assert.Equal(SingleCount, syntheticLeaseSemaphore.CurrentCount);
        Assert.Empty(Assert.IsAssignableFrom<ICollection>(checkedOutBoundedField!.GetValue(boundedMutateFactory)));

        await boundedMutateFactory.DisposeAsync();
        Assert.Equal(boundedMutateMetrics.CreatedCount, boundedMutateMetrics.DisposeCount);
        Assert.Equal(ZeroCount, boundedMutateMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, boundedMutateMetrics.ActiveOpenCount);

        // 4. Real production GenericDbDriverFactory(EDb.DuckDb, DataSource=:memory:) checkout -> WithDatabaseType(EDb.Postgres) -> ReleaseConnectionAsync -> DisposeAsync
        var duckOptions = new DuckDbConnectOptions();
        duckOptions.SetConnectionString("DataSource=:memory:");
        var realFactory = new GenericDbDriverFactory(EDb.DuckDb, duckOptions, SingleCount);
        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, realFactory.PoolStrategy);

        var realConn = await realFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(realConn);
        Assert.True(realConn!.Driver.IsValidSession);

        var realCheckedOut = Assert.IsAssignableFrom<ICollection>(checkedOutBoundedField.GetValue(realFactory));
        Assert.Single(realCheckedOut);

        var realLeaseGen = poolGenerationField.GetValue(realFactory);
        Assert.NotNull(realLeaseGen);
        var realSemaphoreProp = realLeaseGen!.GetType().GetProperty(
            "Semaphore",
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(realSemaphoreProp);
        var realLeaseSemaphore = Assert.IsType<SemaphoreSlim>(realSemaphoreProp!.GetValue(realLeaseGen));
        Assert.Equal(ZeroCount, realLeaseSemaphore.CurrentCount);

        realFactory.WithDatabaseType(EDb.Postgres);
        Assert.Equal(EDbPoolStrategy.NativeDriverPool, realFactory.PoolStrategy);

        await realFactory.ReleaseConnectionAsync(realConn);
        Assert.False(realConn.Driver.IsValidSession);
        Assert.Empty(realCheckedOut);
        Assert.Equal(SingleCount, realLeaseSemaphore.CurrentCount);

        await realFactory.DisposeAsync();

        // 5. MultiplexedSingleton (synthetic Redis) checkout -> Reset(isResetParameters: true) & WithDatabaseType(EDb.Postgres) -> ReleaseConnectionAsync -> DisposeAsync
        var singletonResetMetrics = new SyntheticDriverMetrics();
        var singletonResetFactory = new SyntheticDriverFactory(
            EDb.Redis,
            new SyntheticConnectOption("bug-t5-22-singleton-reset-true"),
            SingleCount,
            EDbPoolStrategy.MultiplexedSingleton,
            singletonResetMetrics,
            followDbTypeStrategy: true);

        var singletonResetConn = await singletonResetFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(singletonResetConn);
        Assert.True(singletonResetConn!.Driver.IsValidSession);

        await singletonResetFactory.Reset(isResetParameters: true);
        await singletonResetFactory.ReleaseConnectionAsync(singletonResetConn);
        Assert.False(singletonResetConn.Driver.IsValidSession);
        await singletonResetFactory.DisposeAsync();
        Assert.Equal(singletonResetMetrics.CreatedCount, singletonResetMetrics.DisposeCount);
        Assert.Equal(ZeroCount, singletonResetMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, singletonResetMetrics.ActiveOpenCount);

        var singletonMutateMetrics = new SyntheticDriverMetrics();
        var singletonMutateFactory = new SyntheticDriverFactory(
            EDb.Redis,
            new SyntheticConnectOption("bug-t5-22-singleton-with-postgres"),
            SingleCount,
            EDbPoolStrategy.MultiplexedSingleton,
            singletonMutateMetrics,
            followDbTypeStrategy: true);

        var singletonMutateConn = await singletonMutateFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(singletonMutateConn);
        Assert.True(singletonMutateConn!.Driver.IsValidSession);

        singletonMutateFactory.WithDatabaseType(EDb.Postgres);
        Assert.Equal(EDbPoolStrategy.NativeDriverPool, singletonMutateFactory.PoolStrategy);
        await singletonMutateFactory.ReleaseConnectionAsync(singletonMutateConn);
        Assert.False(singletonMutateConn.Driver.IsValidSession);
        await singletonMutateFactory.DisposeAsync();
        Assert.Equal(singletonMutateMetrics.CreatedCount, singletonMutateMetrics.DisposeCount);
        Assert.Equal(ZeroCount, singletonMutateMetrics.DoubleDisposeCount);
        Assert.Equal(ZeroCount, singletonMutateMetrics.ActiveOpenCount);

        output.WriteLine(
            "[PASS] BUG-T5-22 regression verified: ReleaseConnectionAsync routes by active lease ownership across Reset(isResetParameters: true) and WithDatabaseType(...) on NativeDriverPool, BoundedFactoryPool, MultiplexedSingleton, and real GenericDbDriverFactory(EDb.DuckDb) with 0 leaks and semaphore permit released.");
    }

    #endregion

    #region 1d. Gateway Silent-Drop / TCP RST Zombie Connection Recovery

    [Theory]
    [InlineData("SELECT id, name FROM acc_srv_account")]
    [InlineData("WITH active_users AS (SELECT 1) SELECT * FROM active_users")]
    [InlineData("SHOW server_version")]
    [InlineData("GET session:token:123")]
    [InlineData("MATCH (n:Patient) RETURN n")]
    [InlineData("/* gateway ping */ SELECT 1")]
    [InlineData("-- comment line\nSELECT 1")]
    public async Task GatewayDrop_ReadAndIdempotentStringCommands_ShouldRecoverImmediatelyUnder50ms(string readSql)
    {
        Assert.True(BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(readSql));

        // 1. Test ExecuteAsync(string, ...) recovery
        var execMetrics = new SyntheticDriverMetrics();
        int execAttempt = ZeroCount;
        var execFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("gw-read-exec"),
            MediumPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            execMetrics,
            onExecute: (driver, _) =>
            {
                if (Interlocked.Increment(ref execAttempt) == SingleCount)
                {
                    driver.SimulateGatewayDrop();
                    throw new IOException("Simulated Gateway TCP RST mid-flight.");
                }

                return Task.FromResult<INpOnWrapperResult>(new SyntheticWrapperResult(isSuccess: true));
            });
        var execWrapper = new TestFactoryWrapper(execFactory);

        var execSw = Stopwatch.StartNew();
        var execResult = await execWrapper.ExecuteAsync(readSql, []);
        execSw.Stop();

        Assert.NotNull(execResult);
        Assert.True(execResult!.Status);
        Assert.Equal(ExpectedRetryAttemptTotal, execMetrics.ExecuteCount);
        Assert.True(execSw.ElapsedMilliseconds < ImmediateRecoveryThresholdMs,
            $"Read ExecuteAsync recovery for '{readSql}' took {execSw.ElapsedMilliseconds}ms (expected < {ImmediateRecoveryThresholdMs}ms).");

        // 2. Test QueryAsync<T>(string) recovery
        var queryMetrics = new SyntheticDriverMetrics();
        int queryAttempt = ZeroCount;
        var queryFactory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("gw-read-query"),
            MediumPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            queryMetrics,
            onExecute: (driver, _) =>
            {
                if (Interlocked.Increment(ref queryAttempt) == SingleCount)
                {
                    driver.SimulateGatewayDrop();
                    throw new SocketException((int)SocketError.ConnectionReset);
                }

                return Task.FromResult<INpOnWrapperResult>(new SyntheticWrapperResult(isSuccess: true));
            });
        var queryWrapper = new TestFactoryWrapper(queryFactory);

        var querySw = Stopwatch.StartNew();
        var rows = await queryWrapper.QueryAsync<SyntheticQueryRow>(readSql);
        querySw.Stop();

        Assert.Single(rows);
        Assert.Equal(ExpectedRetryAttemptTotal, queryMetrics.ExecuteCount);
        Assert.True(querySw.ElapsedMilliseconds < ImmediateRecoveryThresholdMs,
            $"Read QueryAsync recovery for '{readSql}' took {querySw.ElapsedMilliseconds}ms (expected < {ImmediateRecoveryThresholdMs}ms).");

        await execFactory.Reset();
        await queryFactory.Reset();
    }

    [Theory]
    [InlineData("INSERT INTO orders(id) VALUES (1)")]
    [InlineData("UPDATE orders SET status = 2 WHERE id = 1")]
    [InlineData("DELETE FROM orders WHERE id = 1")]
    [InlineData("MERGE INTO orders USING staged ON orders.id = staged.id")]
    [InlineData("DROP TABLE temp_audit")]
    [InlineData("ALTER TABLE orders ADD COLUMN note TEXT")]
    [InlineData("CREATE TABLE temp_items(id INT)")]
    [InlineData("TRUNCATE TABLE audit_buffer")]
    public async Task GatewayDrop_NonIdempotentWriteStringCommands_ShouldExecuteOnceAndThrowWithoutBlindRetry(
        string writeSql)
    {
        Assert.False(BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(writeSql));

        var metrics = new SyntheticDriverMetrics();
        var factory = new SyntheticDriverFactory(
            EDb.Postgres,
            new SyntheticConnectOption("gw-write-guard"),
            MediumPoolSize,
            EDbPoolStrategy.NativeDriverPool,
            metrics,
            onExecute: (driver, _) =>
            {
                driver.SimulateGatewayDrop();
                throw new IOException("Simulated Gateway TCP RST during write.");
            });
        var wrapper = new TestFactoryWrapper(factory);

        await Assert.ThrowsAsync<IOException>(async () =>
            await wrapper.ExecuteAsync(writeSql, []));

        // Critical write-safety invariant: executed EXACTLY ONCE, never blindly retried mid-flight.
        Assert.Equal(SingleCount, metrics.ExecuteCount);
        Assert.Equal(ZeroCount, metrics.ActiveOpenCount);

        await factory.Reset();
    }

    [Fact]
    public async Task BoundedFactoryPool_ExpiredIdleAndMaxLifetimeConnections_ShouldBeClosedAndReplacedBeforeCheckout()
    {
        // Case 1: Idle lifetime expiry (LastUsedUtc > ConnectionIdleLifetime)
        var idleMetrics = new SyntheticDriverMetrics();
        var idleFactory = new SyntheticDriverFactory(
            EDb.Sqlite,
            new SyntheticConnectOption("ttl-idle"),
            MediumPoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            idleMetrics)
        {
            ConnectionIdleLifetime = TimeSpan.FromSeconds(IdleLifetimeThresholdSeconds),
            ConnectionMaxLifetime = TimeSpan.FromSeconds(DefaultMaxLifetimeSeconds),
        };

        var firstIdleConn = await idleFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(firstIdleConn);
        var firstIdleDriver = Assert.IsType<SyntheticPoolDriver>(firstIdleConn!.Driver);
        int firstIdleDriverId = firstIdleDriver.DriverId;
        await idleFactory.ReleaseConnectionAsync(firstIdleConn);

        // Simulate idle expiration while sitting in the pool
        firstIdleDriver.ForcedLastUsedUtc = DateTime.UtcNow.AddSeconds(-BackdateIdleSeconds);

        var secondIdleConn = await idleFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(secondIdleConn);
        var secondIdleDriver = Assert.IsType<SyntheticPoolDriver>(secondIdleConn!.Driver);

        Assert.NotEqual(firstIdleDriverId, secondIdleDriver.DriverId);
        Assert.False(firstIdleDriver.IsValidSession);
        Assert.True(secondIdleDriver.IsValidSession);
        Assert.True(idleMetrics.CloseCount >= SingleCount);

        await idleFactory.ReleaseConnectionAsync(secondIdleConn);
        await idleFactory.Reset();

        // Case 2: Max lifetime expiry (CreatedUtc > ConnectionMaxLifetime)
        var maxMetrics = new SyntheticDriverMetrics();
        var maxFactory = new SyntheticDriverFactory(
            EDb.DuckDb,
            new SyntheticConnectOption("ttl-max"),
            MediumPoolSize,
            EDbPoolStrategy.BoundedFactoryPool,
            maxMetrics)
        {
            ConnectionIdleLifetime = TimeSpan.FromSeconds(DefaultMaxLifetimeSeconds),
            ConnectionMaxLifetime = TimeSpan.FromSeconds(MaxLifetimeThresholdSeconds),
        };

        var firstMaxConn = await maxFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(firstMaxConn);
        var firstMaxDriver = Assert.IsType<SyntheticPoolDriver>(firstMaxConn!.Driver);
        int firstMaxDriverId = firstMaxDriver.DriverId;
        await maxFactory.ReleaseConnectionAsync(firstMaxConn);

        // Simulate max-lifetime expiration while sitting in the pool
        firstMaxDriver.ForcedCreatedUtc = DateTime.UtcNow.AddSeconds(-BackdateMaxLifetimeSeconds);

        var secondMaxConn = await maxFactory.GetConnectionAsync(CancellationToken.None);
        Assert.NotNull(secondMaxConn);
        var secondMaxDriver = Assert.IsType<SyntheticPoolDriver>(secondMaxConn!.Driver);

        Assert.NotEqual(firstMaxDriverId, secondMaxDriver.DriverId);
        Assert.False(firstMaxDriver.IsValidSession);
        Assert.True(secondMaxDriver.IsValidSession);
        Assert.True(maxMetrics.CloseCount >= SingleCount);

        await maxFactory.ReleaseConnectionAsync(secondMaxConn);
        await maxFactory.Reset();

        output.WriteLine("[PASS] BoundedFactoryPool proactively evicted both Idle-expired and MaxLifetime-expired connections.");
    }

    [Fact]
    public async Task MultiplexedSingleton_GatewayDrop_ShouldInvalidateDeadSingletonAndSeamlessReconnect()
    {
        var metrics = new SyntheticDriverMetrics();
        int executionSequence = ZeroCount;
        var seenDriverIds = new ConcurrentQueue<int>();

        var factory = new SyntheticDriverFactory(
            EDb.Cassandra,
            new SyntheticConnectOption("singleton-gw-drop"),
            MediumPoolSize,
            EDbPoolStrategy.MultiplexedSingleton,
            metrics,
            onExecute: (driver, _) =>
            {
                int seq = Interlocked.Increment(ref executionSequence);
                seenDriverIds.Enqueue(driver.DriverId);

                if (seq == ExpectedRetryAttemptTotal)
                {
                    driver.SimulateGatewayDrop();
                    throw new EndOfStreamException("Simulated Gateway silent drop on multiplexed singleton.");
                }

                return Task.FromResult<INpOnWrapperResult>(new SyntheticWrapperResult(isSuccess: true));
            });
        var wrapper = new TestFactoryWrapper(factory);

        // Command 1: healthy singleton #1
        var firstRes = await wrapper.ExecuteAsync("SELECT id FROM events", []);
        Assert.NotNull(firstRes);
        Assert.True(firstRes!.Status);
        Assert.Equal(SingleCount, metrics.OpenCount);

        // Command 2: drops on singleton #1 mid-flight -> invalidates -> immediately reconnects singleton #2 and succeeds
        var sw = Stopwatch.StartNew();
        var recoveredRes = await wrapper.ExecuteAsync("SELECT id FROM events", []);
        sw.Stop();

        Assert.NotNull(recoveredRes);
        Assert.True(recoveredRes!.Status);
        Assert.Equal(ExpectedRetryAttemptTotal, metrics.OpenCount);
        Assert.True(metrics.CloseCount >= SingleCount);
        Assert.True(sw.ElapsedMilliseconds < ImmediateRecoveryThresholdMs,
            $"MultiplexedSingleton recovery took {sw.ElapsedMilliseconds}ms (expected < {ImmediateRecoveryThresholdMs}ms).");

        // Command 3: reuses newly established singleton #2 without reconnecting again
        var thirdRes = await wrapper.ExecuteAsync("SELECT id FROM events", []);
        Assert.NotNull(thirdRes);
        Assert.True(thirdRes!.Status);
        Assert.Equal(ExpectedRetryAttemptTotal, metrics.OpenCount);

        int[] driverOrder = seenDriverIds.ToArray();
        Assert.Equal(driverOrder[ZeroCount], driverOrder[SingleCount]);
        Assert.NotEqual(driverOrder[SingleCount], driverOrder[ExpectedRetryAttemptTotal]);
        Assert.Equal(driverOrder[ExpectedRetryAttemptTotal], driverOrder[ExpectedRetryAttemptTotal + SingleCount]);

        output.WriteLine(
            $"[PASS] MultiplexedSingleton invalidated dead driver #{driverOrder[SingleCount]} and reconnected driver #{driverOrder[ExpectedRetryAttemptTotal]} in {sw.ElapsedMilliseconds}ms.");
        await factory.Reset();
    }

    #endregion

    #region 1e. Real In-Memory / Local End-to-End String Command Execution via BaseDbFactoryWrapper

    [Fact]
    public async Task Sqlite_LiveBaseDbFactoryWrapper_EndToEndAnd50ConcurrentOversubscription_ShouldSucceed()
    {
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"npon_unified_sqlite_{Guid.CreateVersion7():N}.db");
        try
        {
            var option = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetSynchronousMode(ESqliteSynchronousMode.Normal)
                .SetBusyTimeoutMs(SqliteBusyTimeoutMs)
                .SetForeignKeys(true)
                .SetCacheSizeKb(SqliteCacheSizeKb);
            option.SetConnectionString($"Data Source={tempDbPath};Pooling=False;");

            var poolStore = new ObjectPoolStore();
            var factory = new RealSqliteDriverFactory(option, SmallPoolSize, poolStore);
            var wrapper = new TestFactoryWrapper(factory);

            Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, factory.PoolStrategy);

            var createRes = await wrapper.ExecuteAsync(
                "CREATE TABLE unified_devices (id INTEGER PRIMARY KEY, device_name TEXT NOT NULL);",
                []);
            Assert.NotNull(createRes);
            Assert.True(createRes!.Status);

            var insertRes = await wrapper.ExecuteAsync(
                $"INSERT INTO unified_devices (id, device_name) VALUES ({RealDriverRowIdOne}, 'ECG-Alpha'), ({RealDriverRowIdTwo}, 'SpO2-Beta');",
                []);
            Assert.NotNull(insertRes);
            Assert.True(insertRes!.Status);

            // Real Dynamic IL Emit QueryAsync<T>(string)
            var singleRows = await wrapper.QueryAsync<RealSqlRowRModel>(
                "SELECT id, device_name FROM unified_devices ORDER BY id ASC;");
            Assert.Equal(RealDriverExpectedRowCount, singleRows.Count);
            Assert.Equal(RealDriverRowIdOne, singleRows[ZeroCount].Id);
            Assert.Equal("ECG-Alpha", singleRows[ZeroCount].DeviceName);
            Assert.Equal(RealDriverRowIdTwo, singleRows[SingleCount].Id);
            Assert.Equal("SpO2-Beta", singleRows[SingleCount].DeviceName);

            // Oversubscription stress: c = 50 concurrent string queries against maxPoolSize = 4
            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(ZeroCount, ConcurrencyFifty).Select(async _ =>
            {
                var rows = await wrapper.QueryAsync<RealSqlRowRModel>(
                    "SELECT id, device_name FROM unified_devices ORDER BY id ASC;");
                Assert.Equal(RealDriverExpectedRowCount, rows.Count);
                Assert.Equal("ECG-Alpha", rows[ZeroCount].DeviceName);
                Assert.Equal("SpO2-Beta", rows[SingleCount].DeviceName);
            }).ToArray();

            await Task.WhenAll(tasks);
            sw.Stop();

            Assert.True(sw.ElapsedMilliseconds < MaxRealDriverOversubscriptionElapsedMs,
                $"Live SQLite c={ConcurrencyFifty} over maxPool={SmallPoolSize} took {sw.ElapsedMilliseconds}ms.");

            output.WriteLine(
                $"[PASS] Live SQLite via BaseDbFactoryWrapper: CREATE/INSERT/SELECT + c={ConcurrencyFifty} over maxPool={SmallPoolSize} completed in {sw.ElapsedMilliseconds}ms.");
            await factory.Reset();
        }
        finally
        {
            TryDeleteFile(tempDbPath);
            TryDeleteFile($"{tempDbPath}-wal");
            TryDeleteFile($"{tempDbPath}-shm");
        }
    }

    [Fact]
    public async Task DuckDb_LiveBaseDbFactoryWrapper_EndToEndAnd50ConcurrentOversubscription_ShouldSucceed()
    {
        // 1. Live :memory: verification via BaseDbFactoryWrapper
        var memOption = new DuckDbConnectOptions();
        memOption.SetConnectionString("DataSource=:memory:");
        var memPoolStore = new ObjectPoolStore();
        var memFactory = new RealDuckDbDriverFactory(memOption, SingleCount, memPoolStore);
        var memWrapper = new TestFactoryWrapper(memFactory);

        Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, memFactory.PoolStrategy);
        var memRows = await memWrapper.QueryAsync<RealSqlRowRModel>(
            $"SELECT {DuckDbMemoryExpectedId} AS id, 'DuckMem-OK' AS device_name;");
        Assert.Single(memRows);
        Assert.Equal(DuckDbMemoryExpectedId, memRows[ZeroCount].Id);
        Assert.Equal("DuckMem-OK", memRows[ZeroCount].DeviceName);
        await memFactory.Reset();

        // 2. Live temp file DB for shared table across maxPoolSize = 4 + c = 50 concurrent oversubscription
        string tempDuckDbPath = Path.Combine(Path.GetTempPath(), $"npon_unified_duckdb_{Guid.CreateVersion7():N}.duckdb");
        try
        {
            var fileOption = new DuckDbConnectOptions();
            fileOption.SetConnectionString($"DataSource={tempDuckDbPath}");
            var filePoolStore = new ObjectPoolStore();
            var fileFactory = new RealDuckDbDriverFactory(fileOption, SmallPoolSize, filePoolStore);
            var fileWrapper = new TestFactoryWrapper(fileFactory);

            Assert.Equal(EDbPoolStrategy.BoundedFactoryPool, fileFactory.PoolStrategy);

            var createRes = await fileWrapper.ExecuteAsync(
                "CREATE TABLE unified_olap_devices (id INTEGER, device_name VARCHAR);",
                []);
            Assert.NotNull(createRes);
            Assert.True(createRes!.Status);

            var insertRes = await fileWrapper.ExecuteAsync(
                $"INSERT INTO unified_olap_devices VALUES ({RealDriverRowIdOne}, 'MRI-Core'), ({RealDriverRowIdTwo}, 'CT-Scanner');",
                []);
            Assert.NotNull(insertRes);
            Assert.True(insertRes!.Status);

            var singleRows = await fileWrapper.QueryAsync<RealSqlRowRModel>(
                "SELECT id, device_name FROM unified_olap_devices ORDER BY id ASC;");
            Assert.Equal(RealDriverExpectedRowCount, singleRows.Count);
            Assert.Equal(RealDriverRowIdOne, singleRows[ZeroCount].Id);
            Assert.Equal("MRI-Core", singleRows[ZeroCount].DeviceName);
            Assert.Equal(RealDriverRowIdTwo, singleRows[SingleCount].Id);
            Assert.Equal("CT-Scanner", singleRows[SingleCount].DeviceName);

            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(ZeroCount, ConcurrencyFifty).Select(async _ =>
            {
                var rows = await fileWrapper.QueryAsync<RealSqlRowRModel>(
                    "SELECT id, device_name FROM unified_olap_devices ORDER BY id ASC;");
                Assert.Equal(RealDriverExpectedRowCount, rows.Count);
                Assert.Equal("MRI-Core", rows[ZeroCount].DeviceName);
                Assert.Equal("CT-Scanner", rows[SingleCount].DeviceName);
            }).ToArray();

            await Task.WhenAll(tasks);
            sw.Stop();

            Assert.True(sw.ElapsedMilliseconds < MaxRealDriverOversubscriptionElapsedMs,
                $"Live DuckDB c={ConcurrencyFifty} over maxPool={SmallPoolSize} took {sw.ElapsedMilliseconds}ms.");

            output.WriteLine(
                $"[PASS] Live DuckDB via BaseDbFactoryWrapper: :memory: + temp-file CREATE/INSERT/SELECT + c={ConcurrencyFifty} over maxPool={SmallPoolSize} completed in {sw.ElapsedMilliseconds}ms.");
            await fileFactory.Reset();
        }
        finally
        {
            TryDeleteFile(tempDuckDbPath);
            TryDeleteFile($"{tempDuckDbPath}.wal");
        }
    }

    #endregion

    #region 1f. All-15-Driver Unified String-Command Contract

    [Fact]
    public void All15DriversAndScyllaDb_UnifiedNpOnDbCommandContract_ShouldResolveLanguageAndStrategy()
    {
        var contracts = new (EDb DbType, EDbLanguage ExpectedLanguage, EDbPoolStrategy ExpectedStrategy, string SampleCommand)[]
        {
            (EDb.Postgres, EDbLanguage.Sql, EDbPoolStrategy.NativeDriverPool, "SELECT 1"),
            (EDb.YugaBytePg, EDbLanguage.Sql, EDbPoolStrategy.NativeDriverPool, "SELECT 1"),
            (EDb.Mssql, EDbLanguage.Sql, EDbPoolStrategy.NativeDriverPool, "SELECT 1"),
            (EDb.MySql, EDbLanguage.Sql, EDbPoolStrategy.NativeDriverPool, "SELECT 1"),
            (EDb.ClickHouse, EDbLanguage.Sql, EDbPoolStrategy.NativeDriverPool, "SELECT 1"),
            (EDb.Cassandra, EDbLanguage.Cql, EDbPoolStrategy.MultiplexedSingleton, "SELECT now() FROM system.local"),
            (EDb.ScyllaDb, EDbLanguage.Cql, EDbPoolStrategy.MultiplexedSingleton, "SELECT now() FROM system.local"),
            (EDb.MongoDb, EDbLanguage.Bson, EDbPoolStrategy.MultiplexedSingleton, "{\"find\":\"accounts\"}"),
            (EDb.Redis, EDbLanguage.Json, EDbPoolStrategy.MultiplexedSingleton, "GET session:key"),
            (EDb.ElasticSearch, EDbLanguage.Json, EDbPoolStrategy.MultiplexedSingleton, "{\"query\":{\"match_all\":{}}}"),
            (EDb.Neo4J, EDbLanguage.Cypher, EDbPoolStrategy.MultiplexedSingleton, "MATCH (n) RETURN n LIMIT 1"),
            (EDb.MinIo, EDbLanguage.Json, EDbPoolStrategy.MultiplexedSingleton, "{\"bucket\":\"dicom\",\"action\":\"list\"}"),
            (EDb.Mqtt, EDbLanguage.Json, EDbPoolStrategy.MultiplexedSingleton, "{\"topic\":\"iot/vitals\",\"qos\":1}"),
            (EDb.Nats, EDbLanguage.Json, EDbPoolStrategy.MultiplexedSingleton, "{\"subject\":\"events.telemetry\"}"),
            (EDb.Sqlite, EDbLanguage.Sql, EDbPoolStrategy.BoundedFactoryPool, "SELECT 1"),
            (EDb.DuckDb, EDbLanguage.Sql, EDbPoolStrategy.BoundedFactoryPool, "SELECT 1"),
        };

        Assert.Equal(ExpectedValidDbContractCount, contracts.Length);

        foreach (var (dbType, expectedLanguage, expectedStrategy, sampleCommand) in contracts)
        {
            Assert.True(dbType.IsValid());
            Assert.Equal(expectedLanguage, dbType.ChooseLanguage());
            Assert.Equal(expectedStrategy, dbType.GetPoolStrategy());

            var command = new NpOnDbCommand(dbType, sampleCommand);
            Assert.Equal(dbType, command.DataBaseType);
            Assert.Equal(expectedLanguage, command.DatabaseLanguage);
            Assert.Equal(sampleCommand, command.CommandText);
            Assert.True(command.IsValidCommandText);
        }

        Assert.False(EDb.Unknown.IsValid());
        Assert.Throws<NotSupportedException>(() => EDb.Unknown.ChooseLanguage());

        output.WriteLine($"[PASS] Verified NpOnDbCommand string contract, EDbLanguage, and EDbPoolStrategy for all {contracts.Length} DB types.");
    }

    #endregion

    #region Private Test Helpers

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors for temp test files.
        }
    }

    public sealed class RealSqlRowRModel : NpOnBaseGrpcObject
    {
        public int Id { get; set; }
        public string? DeviceName { get; set; }

        public override Dictionary<string, string>? FieldMap { get; protected set; }

        public RealSqlRowRModel()
        {
            CreateDefaultFieldMapper();
        }

        protected override void FieldMapper()
        {
            FieldMap ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            FieldMap[nameof(Id)] = "id";
            FieldMap[nameof(DeviceName)] = "device_name";
        }
    }

    private sealed class SyntheticQueryRow
    {
        public int Id { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    private sealed class SyntheticWrapperResult : NpOnWrapperResult
    {
        public SyntheticWrapperResult(bool isSuccess)
        {
            if (isSuccess)
            {
                SetSuccess();
            }
            else
            {
                SetFail(EDbError.Command);
            }
        }
    }

    private sealed class SyntheticDriverMetrics
    {
        private int _nextDriverId;
        private int _createdCount;
        private int _openCount;
        private int _closeCount;
        private int _executeCount;
        private int _activeOpenCount;
        private int _maxObservedActiveOpenCount;
        private int _activeExecuteCount;
        private int _maxObservedConcurrentExecutes;
        private int _disposeCount;
        private int _doubleDisposeCount;
        private int _disconnectCompletedCount;

        public ConcurrentDictionary<int, byte> OpenedDriverIds { get; } = new();

        public int CreatedCount => Volatile.Read(ref _createdCount);
        public int OpenCount => Volatile.Read(ref _openCount);
        public int CloseCount => Volatile.Read(ref _closeCount);
        public int ExecuteCount => Volatile.Read(ref _executeCount);
        public int ActiveOpenCount => Volatile.Read(ref _activeOpenCount);
        public int MaxObservedActiveOpenCount => Volatile.Read(ref _maxObservedActiveOpenCount);
        public int MaxObservedConcurrentExecutes => Volatile.Read(ref _maxObservedConcurrentExecutes);
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public int DoubleDisposeCount => Volatile.Read(ref _doubleDisposeCount);
        public int DisconnectCompletedCount => Volatile.Read(ref _disconnectCompletedCount);

        public int NextDriverId()
        {
            Interlocked.Increment(ref _createdCount);
            return Interlocked.Increment(ref _nextDriverId);
        }

        public void RecordOpen(int driverId)
        {
            Interlocked.Increment(ref _openCount);
            OpenedDriverIds.TryAdd(driverId, byte.MinValue);
            int current = Interlocked.Increment(ref _activeOpenCount);
            UpdateMax(ref _maxObservedActiveOpenCount, current);
        }

        public void RecordClose()
        {
            Interlocked.Increment(ref _closeCount);
            Interlocked.Decrement(ref _activeOpenCount);
        }

        public void RecordExecuteStart()
        {
            Interlocked.Increment(ref _executeCount);
            int current = Interlocked.Increment(ref _activeExecuteCount);
            UpdateMax(ref _maxObservedConcurrentExecutes, current);
        }

        public void RecordExecuteEnd()
        {
            Interlocked.Decrement(ref _activeExecuteCount);
        }

        public void RecordDispose(int perDriverDisposeCallCount)
        {
            Interlocked.Increment(ref _disposeCount);
            if (perDriverDisposeCallCount > SingleCount)
            {
                Interlocked.Increment(ref _doubleDisposeCount);
            }
        }

        public void RecordDisconnectCompleted()
        {
            Interlocked.Increment(ref _disconnectCompletedCount);
        }

        private static void UpdateMax(ref int target, int candidate)
        {
            while (true)
            {
                int current = Volatile.Read(ref target);
                if (candidate <= current)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref target, candidate, current) == current)
                {
                    return;
                }
            }
        }
    }

    private sealed class SyntheticConnectOption : NpOnDbConnectOption<SyntheticPoolDriver>
    {
        public SyntheticConnectOption(string codeSuffix)
        {
            SetConnectionString($"synthetic://{codeSuffix}");
            SetSessionTimeout(DefaultSessionTimeoutSeconds);
        }

        public override bool IsConnectValid() => true;
    }

    private sealed class SyntheticPoolDriver : NpOnDbDriver
    {
        private readonly SyntheticDriverMetrics _metrics;
        private readonly EDbPoolStrategy _strategy;
        private readonly int _asyncWorkDelayMs;
        private readonly Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? _onExecute;
        private readonly bool _asyncYieldOnConnect;
        private readonly bool _asyncYieldOnDisconnect;
        private readonly int _asyncDisconnectDelayMs;
        private int _isOpenState;
        private int _disposeCoreCount;

        public int DriverId { get; }
        public DateTime? ForcedCreatedUtc { get; set; }
        public DateTime? ForcedLastUsedUtc { get; set; }

        public override string Name { get; set; } = "SyntheticPoolDriver";
        public override string Version { get; set; } = "2.0";
        public override bool IsValidSession => Volatile.Read(ref _isOpenState) == SingleCount;
        public override EDbPoolStrategy? PreferredPoolStrategy => _strategy;
        public override DateTime CreatedUtc => ForcedCreatedUtc ?? base.CreatedUtc;
        public override DateTime LastUsedUtc => ForcedLastUsedUtc ?? base.LastUsedUtc;

        public SyntheticPoolDriver(
            INpOnConnectOption option,
            SyntheticDriverMetrics metrics,
            EDbPoolStrategy strategy,
            int asyncWorkDelayMs,
            Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? onExecute,
            bool asyncYieldOnDisconnect = false,
            bool asyncYieldOnConnect = false,
            int asyncDisconnectDelayMs = ZeroCount)
            : base(option)
        {
            _metrics = metrics;
            _strategy = strategy;
            _asyncWorkDelayMs = asyncWorkDelayMs;
            _onExecute = onExecute;
            _asyncYieldOnDisconnect = asyncYieldOnDisconnect;
            _asyncYieldOnConnect = asyncYieldOnConnect;
            _asyncDisconnectDelayMs = asyncDisconnectDelayMs;
            DriverId = metrics.NextDriverId();
        }

        public void SimulateGatewayDrop()
        {
            if (Interlocked.Exchange(ref _isOpenState, ZeroCount) == SingleCount)
            {
                _metrics.RecordClose();
            }
        }

        public override async Task ConnectAsync(CancellationToken cancellationToken)
        {
            if (_asyncYieldOnConnect)
            {
                await Task.Yield();
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref _isOpenState, SingleCount, ZeroCount) == ZeroCount)
            {
                _metrics.RecordOpen(DriverId);
            }
        }

        public override async Task DisconnectAsync()
        {
            if (_asyncYieldOnDisconnect)
            {
                await Task.Yield();
            }

            if (_asyncDisconnectDelayMs > ZeroCount)
            {
                await Task.Delay(_asyncDisconnectDelayMs).ConfigureAwait(false);
            }

            if (Interlocked.Exchange(ref _isOpenState, ZeroCount) == SingleCount)
            {
                _metrics.RecordClose();
            }

            _metrics.RecordDisconnectCompleted();
        }

        protected override ValueTask DisposeAsyncCore()
        {
            int count = Interlocked.Increment(ref _disposeCoreCount);
            _metrics.RecordDispose(count);
            return base.DisposeAsyncCore();
        }

        public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
        {
            _metrics.RecordExecuteStart();
            try
            {
                if (_asyncWorkDelayMs > ZeroCount)
                {
                    await Task.Delay(_asyncWorkDelayMs).ConfigureAwait(false);
                }

                if (_onExecute != null)
                {
                    return await _onExecute(this, command).ConfigureAwait(false);
                }

                return new SyntheticWrapperResult(isSuccess: true);
            }
            finally
            {
                _metrics.RecordExecuteEnd();
            }
        }

        public override async Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand? command) where T : class
        {
            _ = await Execute(command).ConfigureAwait(false);
            if (typeof(T) == typeof(SyntheticQueryRow))
            {
                var row = new SyntheticQueryRow { Id = DriverId, Label = "ok" };
                return [(row as T)!];
            }

            return [];
        }
    }

    private sealed class SyntheticDriverFactory : BaseDbDriverFactory
    {
        private readonly SyntheticDriverMetrics _metrics;
        private readonly EDbPoolStrategy _strategy;
        private readonly int _asyncWorkDelayMs;
        private readonly Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? _onExecute;
        private readonly bool _asyncYieldOnDisconnect;
        private readonly bool _asyncYieldOnConnect;
        private readonly int _asyncDisconnectDelayMs;
        private readonly bool _followDbTypeStrategy;

        public SyntheticDriverFactory(
            EDb dbType,
            INpOnConnectOption option,
            int connectionNumber,
            EDbPoolStrategy strategy,
            SyntheticDriverMetrics metrics,
            int asyncWorkDelayMs = ZeroCount,
            Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? onExecute = null,
            bool asyncYieldOnDisconnect = false,
            bool asyncYieldOnConnect = false,
            int asyncDisconnectDelayMs = ZeroCount,
            bool followDbTypeStrategy = false)
            : base(dbType, option, connectionNumber)
        {
            _metrics = metrics;
            _strategy = strategy;
            _asyncWorkDelayMs = asyncWorkDelayMs;
            _onExecute = onExecute;
            _asyncYieldOnDisconnect = asyncYieldOnDisconnect;
            _asyncYieldOnConnect = asyncYieldOnConnect;
            _asyncDisconnectDelayMs = asyncDisconnectDelayMs;
            _followDbTypeStrategy = followDbTypeStrategy;
        }

        protected override NpOnDbConnection InitConnection()
        {
            var effectiveStrategy = _followDbTypeStrategy
                ? (DbType ?? EDb.Unknown).GetPoolStrategy()
                : _strategy;
            var driver = new SyntheticPoolDriver(
                Option!,
                _metrics,
                effectiveStrategy,
                _asyncWorkDelayMs,
                _onExecute,
                _asyncYieldOnDisconnect,
                _asyncYieldOnConnect,
                _asyncDisconnectDelayMs);
            return new NpOnDbConnection<SyntheticPoolDriver>(driver);
        }
    }

    private sealed class TestFactoryWrapper(IDbDriverFactory factory)
        : BaseDbFactoryWrapper(factory, isUseCaching: false);

    private sealed class TransientObjectDisposedDriverFactory(IDbDriverFactory inner) : IDbDriverFactory
    {
        private int _getConnectionCalls;
        public int GetConnectionCallCount => Volatile.Read(ref _getConnectionCalls);
        public bool IsDisposed => inner.IsDisposed;
        public int GetAliveConnectionNumbers => inner.GetAliveConnectionNumbers;
        public long ConnectionTimeoutSessions() => inner.ConnectionTimeoutSessions();
        public int GetConnectionNumbers => inner.GetConnectionNumbers;
        public EDb GetDbType() => inner.GetDbType();
        public List<NpOnDbConnection>? ValidConnections => inner.ValidConnections;
        public NpOnDbConnection? FirstValidConnection => inner.FirstValidConnection;
        public string DriverOptionKey => inner.DriverOptionKey;
        public EDbPoolStrategy PoolStrategy => inner.PoolStrategy;

        public ValueTask<NpOnDbConnection?> GetConnectionAsync()
            => GetConnectionAsync(CancellationToken.None);

        public ValueTask<NpOnDbConnection?> GetConnectionAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _getConnectionCalls) == SingleCount)
            {
                return ValueTask.FromException<NpOnDbConnection?>(
                    new ObjectDisposedException("TransientSocketPool"));
            }

            return inner.GetConnectionAsync(cancellationToken);
        }

        public void ReleaseConnection(NpOnDbConnection connection) => inner.ReleaseConnection(connection);
        public ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection) => inner.ReleaseConnectionAsync(connection);
        public IDbDriverFactory WithDatabaseType(EDb eDb) => inner.WithDatabaseType(eDb);
        public IDbDriverFactory WithOption(INpOnConnectOption option) => inner.WithOption(option);
        public IDbDriverFactory CreateConnections(int connectionNumber = SingleCount) => inner.CreateConnections(connectionNumber);
        public Task<IDbDriverFactory> Reset(bool isResetParameters = false) => inner.Reset(isResetParameters);
        public Task<int> OpenConnections(int connectionNumber = SingleCount, bool isAutoFixConnectionNumber = true, bool isUseException = false)
            => inner.OpenConnections(connectionNumber, isAutoFixConnectionNumber, isUseException);
    }

    private sealed class RealSqliteDriverFactory(
        INpOnConnectOption option,
        int connectionNumber,
        IObjectPoolStore objectPoolStore)
        : BaseDbDriverFactory(EDb.Sqlite, option, connectionNumber)
    {
        protected override NpOnDbConnection InitConnection()
        {
            var driver = new SqliteDriver(Option!, objectPoolStore);
            return new NpOnDbConnection<SqliteDriver>(driver);
        }
    }

    private sealed class RealDuckDbDriverFactory(
        INpOnConnectOption option,
        int connectionNumber,
        IObjectPoolStore objectPoolStore)
        : BaseDbDriverFactory(EDb.DuckDb, option, connectionNumber)
    {
        protected override NpOnDbConnection InitConnection()
        {
            var driver = new DuckDbDriver(Option!, objectPoolStore);
            return new NpOnDbConnection<DuckDbDriver>(driver);
        }
    }

    #endregion
}
