using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Net.Sockets;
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

        public ConcurrentDictionary<int, byte> OpenedDriverIds { get; } = new();

        public int CreatedCount => Volatile.Read(ref _createdCount);
        public int OpenCount => Volatile.Read(ref _openCount);
        public int CloseCount => Volatile.Read(ref _closeCount);
        public int ExecuteCount => Volatile.Read(ref _executeCount);
        public int ActiveOpenCount => Volatile.Read(ref _activeOpenCount);
        public int MaxObservedActiveOpenCount => Volatile.Read(ref _maxObservedActiveOpenCount);
        public int MaxObservedConcurrentExecutes => Volatile.Read(ref _maxObservedConcurrentExecutes);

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
        private int _isOpenState;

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
            Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? onExecute)
            : base(option)
        {
            _metrics = metrics;
            _strategy = strategy;
            _asyncWorkDelayMs = asyncWorkDelayMs;
            _onExecute = onExecute;
            DriverId = metrics.NextDriverId();
        }

        public void SimulateGatewayDrop()
        {
            if (Interlocked.Exchange(ref _isOpenState, ZeroCount) == SingleCount)
            {
                _metrics.RecordClose();
            }
        }

        public override Task ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref _isOpenState, SingleCount, ZeroCount) == ZeroCount)
            {
                _metrics.RecordOpen(DriverId);
            }

            return Task.CompletedTask;
        }

        public override Task DisconnectAsync()
        {
            if (Interlocked.Exchange(ref _isOpenState, ZeroCount) == SingleCount)
            {
                _metrics.RecordClose();
            }

            return Task.CompletedTask;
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

        public SyntheticDriverFactory(
            EDb dbType,
            INpOnConnectOption option,
            int connectionNumber,
            EDbPoolStrategy strategy,
            SyntheticDriverMetrics metrics,
            int asyncWorkDelayMs = ZeroCount,
            Func<SyntheticPoolDriver, IBaseNpOnDbCommand?, Task<INpOnWrapperResult>>? onExecute = null)
            : base(dbType, option, connectionNumber)
        {
            _metrics = metrics;
            _strategy = strategy;
            _asyncWorkDelayMs = asyncWorkDelayMs;
            _onExecute = onExecute;
        }

        protected override NpOnDbConnection InitConnection()
        {
            var driver = new SyntheticPoolDriver(Option!, _metrics, _strategy, _asyncWorkDelayMs, _onExecute);
            return new NpOnDbConnection<SyntheticPoolDriver>(driver);
        }
    }

    private sealed class TestFactoryWrapper(IDbDriverFactory factory)
        : BaseDbFactoryWrapper(factory, isUseCaching: false);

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
