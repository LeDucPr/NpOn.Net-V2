using System.Collections;
using System.Reflection;
using Cassandra;
using Common.Extensions.NpOn.CommonMode;
using Npgsql;

namespace NpOn.Core.Tests.Infrastructure;

[CollectionDefinition("RabbitMqVerifySerial", DisableParallelization = true)]
public sealed class RabbitMqVerifySerialCollection;

[CollectionDefinition("PostgresSagaVerifySerial", DisableParallelization = true)]
public sealed class PostgresSagaVerifySerialCollection;

[CollectionDefinition("PostgresAndRabbitMqSagaSerial", DisableParallelization = true)]
public sealed class PostgresAndRabbitMqSagaSerialCollection;

[CollectionDefinition("DriverGcBenchmarks", DisableParallelization = true)]
public sealed class DriverGcBenchmarksCollection;

public static class LiveTestEndpoints
{
    public static string PostgresAccountConnStr =>
        GetEnv("NPON_PG_CONN",
            "Host=127.0.0.1;Port=5432;Username=postgres;Password=password;Database=account;Maximum Pool Size=64;Timeout=5;");

    public static string PostgresVerifyConnStr =>
        GetEnv("NPON_PG_VERIFY_CONN",
            "Host=127.0.0.1;Port=5432;Username=postgres;Password=password;Database=saga_verify;Maximum Pool Size=64;Timeout=5;");

    public static string PostgresAdminConnStr =>
        GetEnv("NPON_PG_ADMIN_CONN",
            "Host=127.0.0.1;Port=5432;Username=postgres;Password=password;Database=postgres;Maximum Pool Size=16;Timeout=5;");

    public static string ClickHouseConnStr =>
        GetEnv("NPON_CH_CONN",
            "Host=127.0.0.1;Port=8123;User=default;Password=password;Database=np_on_db;");

    public static string ScyllaHost =>
        GetEnv("NPON_SCYLLA_HOST", "127.0.0.1");

    public static int ScyllaPort =>
        int.TryParse(Environment.GetEnvironmentVariable("NPON_SCYLLA_PORT"), out int p) && p > 0 ? p : 19042;

    public static string ScyllaKeyspace =>
        GetEnv("NPON_SCYLLA_KEYSPACE", ScyllaPort == 9042 ? "scarlight" : "saga_verify_ks");

    public static string MongoConnStr =>
        GetEnv("NPON_MONGO_CONN",
            "mongodb://admin:password@127.0.0.1:27017/?authSource=admin");

    public static string MongoDatabase =>
        GetEnv("NPON_MONGO_DB", "np_on_db");

    public static string MySqlConnStr =>
        GetEnv("NPON_MYSQL_CONN",
            "Server=127.0.0.1;Port=3306;Database=np_on_db;Uid=root;Pwd=root;AllowLoadLocalInfile=true;ConnectionTimeout=5;");

    public static string RabbitMqPrimaryConnStr =>
        GetEnv("NPON_RABBITMQ_CONN",
            "amqp://rabbitmq:password@127.0.0.1:5672/");

    public static string RabbitMqVerifyConnStr =>
        GetEnv("NPON_RABBITMQ_VERIFY_CONN",
            "amqp://rabbitmq:password@127.0.0.1:25672/");

    public static string RabbitMqChaosContainer =>
        GetEnv("NPON_RABBITMQ_CHAOS_CONTAINER", "npon_verify_rabbitmq");

    public static string RedisConnStr =>
        GetEnv("NPON_REDIS_CONN",
            "127.0.0.1:6379,user=default,password=NpOn.Net-V2_Dragonfly");

    private static string GetEnv(string name, string fallback)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "NpOnV2.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate NpOnV2.sln walking up from AppContext.BaseDirectory.");
    }

    public static async Task EnsurePostgresV001SchemaAsync(string? connectionString = null)
    {
        string connStr = connectionString ?? PostgresVerifyConnStr;
        var csb = new NpgsqlConnectionStringBuilder(connStr);
        string targetDb = csb.Database ?? "saga_verify";

        // Ensure target database exists when targeting saga_verify or custom test DB
        if (!string.Equals(targetDb, "postgres", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(targetDb, "account", StringComparison.OrdinalIgnoreCase))
        {
            var adminBuilder = new NpgsqlConnectionStringBuilder(connStr) { Database = "postgres" };
            await using var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString);
            await adminConn.OpenAsync();
            await using var existsCmd = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @db;", adminConn);
            existsCmd.Parameters.AddWithValue("db", targetDb);
            object? exists = await existsCmd.ExecuteScalarAsync();
            if (exists == null)
            {
                string safeDb = targetDb.Replace("\"", "\"\"");
                await using var createDbCmd = new NpgsqlCommand($"CREATE DATABASE \"{safeDb}\";", adminConn);
                await createDbCmd.ExecuteNonQueryAsync();
            }
        }

        string repoRoot = FindRepoRoot();
        string migrationPath = Path.Combine(repoRoot, "Common", "Extensions", "NpOn.Saga", "Migrations", "V001__saga_core.sql");
        string ddl = await File.ReadAllTextAsync(migrationPath);

        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(ddl, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task EnsureScyllaSchemaAndSeedAsync(string? host = null, int? port = null, string? keyspace = null)
    {
        string h = host ?? ScyllaHost;
        int p = port ?? ScyllaPort;
        string ks = keyspace ?? ScyllaKeyspace;

        using var cluster = Cluster.Builder().AddContactPoint(h).WithPort(p).Build();
        using var session = await cluster.ConnectAsync();

        await session.ExecuteAsync(new SimpleStatement(
            $"CREATE KEYSPACE IF NOT EXISTS {ks} WITH replication = {{'class': 'SimpleStrategy', 'replication_factor': 1}};"));

        await session.ExecuteAsync(new SimpleStatement(
            $"""
            CREATE TABLE IF NOT EXISTS {ks}.acc_srv_account (
                id uuid PRIMARY KEY,
                username text,
                password text,
                full_name text,
                email text,
                phone_number text,
                status int,
                created_at timestamp,
                updated_at timestamp
            );
            """));

        await session.ExecuteAsync(new SimpleStatement(
            $"""
            CREATE TABLE IF NOT EXISTS {ks}.test_all_types (
                col_uuid uuid PRIMARY KEY,
                col_ascii ascii,
                col_bigint bigint,
                col_blob blob,
                col_boolean boolean,
                col_date date,
                col_decimal decimal,
                col_double double,
                col_float float,
                col_inet inet,
                col_int int,
                col_smallint smallint,
                col_tinyint tinyint,
                col_time time,
                col_timestamp timestamp,
                col_timeuuid timeuuid,
                col_text text,
                col_varchar varchar,
                col_varint varint,
                col_list list<text>,
                col_set set<int>,
                col_map map<text, int>
            );
            """));

        var existing = await session.ExecuteAsync(new SimpleStatement($"SELECT id FROM {ks}.acc_srv_account LIMIT 1;"));
        if (!existing.Any())
        {
            var seedId = Guid.Parse("01960000-0000-7000-8000-000000000001");
            await session.ExecuteAsync(new SimpleStatement(
                $"INSERT INTO {ks}.acc_srv_account (id, username, password, full_name, email, phone_number, status, created_at, updated_at) " +
                $"VALUES (?, ?, ?, ?, ?, ?, ?, toTimestamp(now()), toTimestamp(now()));",
                seedId, "seed_scylla_user", "seed_hash", "Seed Scylla User", "seed@npon.vn", "0901234567", 1));
        }
    }
}

public static class FieldParityAssert
{
    public static void AssertEqualByProperties<TExpected, TActual>(
        TExpected expected,
        TActual actual,
        params string[] ignoredPropertyNames)
    {
        IReadOnlySet<string>? ignoredSet = ignoredPropertyNames is { Length: > 0 }
            ? new HashSet<string>(ignoredPropertyNames, StringComparer.OrdinalIgnoreCase)
            : null;
        AssertEqualByProperties(expected, actual, ignoredSet);
    }

    public static void AssertEqualByProperties<TExpected, TActual>(
        TExpected expected,
        TActual actual,
        IReadOnlySet<string>? ignoredProperties)
    {
        Assert.NotNull(expected);
        Assert.NotNull(actual);

        var ignored = ignoredProperties != null
            ? new HashSet<string>(ignoredProperties, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var expProps = GetUniqueReadableProperties(typeof(TExpected), ignored);
        var actProps = GetUniqueReadableProperties(typeof(TActual), ignored);

        int compared = 0;
        foreach (var (name, expProp) in expProps)
        {
            if (!actProps.TryGetValue(name, out var actProp))
            {
                var ciMatches = actProps.Where(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (ciMatches.Count == 1)
                {
                    actProp = ciMatches[0].Value;
                }
                else
                {
                    Assert.Fail($"Field parity missing property '{typeof(TExpected).Name}.{name}' on actual type '{typeof(TActual).Name}'.");
                }
            }

            object? expVal = expProp.GetValue(expected);
            object? actVal = actProp!.GetValue(actual);
            AssertValueEqual($"{typeof(TExpected).Name}.{name}", expVal, actVal);
            compared++;
        }

        Assert.True(compared > 0, $"FieldParityAssert compared 0 properties between '{typeof(TExpected).Name}' and '{typeof(TActual).Name}'.");
    }

    private static Dictionary<string, PropertyInfo> GetUniqueReadableProperties(Type type, HashSet<string> ignored)
    {
        var result = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length != 0 || ignored.Contains(prop.Name))
                continue;
            result.TryAdd(prop.Name, prop);
        }
        return result;
    }

    public static void AssertValueEqual(string fieldPath, object? expected, object? actual)
    {
        if (expected is null && actual is null) return;
        if (expected is null || actual is null)
        {
            Assert.Fail($"Field parity mismatch at '{fieldPath}': expected={expected ?? "<null>"}, actual={actual ?? "<null>"}");
        }

        if (expected is DateTime expDt && actual is DateTime actDt)
        {
            DateTime expUtc = expDt.Kind == DateTimeKind.Local ? expDt.ToUniversalTime() : DateTime.SpecifyKind(expDt, DateTimeKind.Utc);
            DateTime actUtc = actDt.Kind == DateTimeKind.Local ? actDt.ToUniversalTime() : DateTime.SpecifyKind(actDt, DateTimeKind.Utc);
            double diffSec = Math.Abs((expUtc - actUtc).TotalSeconds);
            Assert.True(diffSec <= 2.0, $"DateTime mismatch at '{fieldPath}': expected={expDt:O}, actual={actDt:O}");
            return;
        }

        if (expected is DateTimeOffset expDto && actual is DateTimeOffset actDto)
        {
            double diffSec = Math.Abs((expDto.UtcDateTime - actDto.UtcDateTime).TotalSeconds);
            Assert.True(diffSec <= 2.0, $"DateTimeOffset mismatch at '{fieldPath}': expected={expDto:O}, actual={actDto:O}");
            return;
        }

        if (expected is byte[] expBytes && actual is byte[] actBytes)
        {
            Assert.True(expBytes.AsSpan().SequenceEqual(actBytes), $"Byte[] mismatch at '{fieldPath}'");
            return;
        }

        if (expected is IEnumerable expEnum && actual is IEnumerable actEnum && expected is not string && actual is not string)
        {
            var expList = expEnum.Cast<object?>().ToList();
            var actList = actEnum.Cast<object?>().ToList();
            Assert.Equal(expList.Count, actList.Count);
            for (int i = 0; i < expList.Count; i++)
                AssertValueEqual($"{fieldPath}[{i}]", expList[i], actList[i]);
            return;
        }

        if (expected!.GetType().IsEnum && actual!.GetType().IsEnum)
        {
            Assert.Equal(Convert.ToInt64(expected), Convert.ToInt64(actual));
            return;
        }

        Assert.Equal(expected, actual);
    }
}
