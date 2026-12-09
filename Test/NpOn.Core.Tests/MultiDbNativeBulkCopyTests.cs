using System.Data;
using System.Diagnostics;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.Bulk;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using NpOn.Core.Tests.Infrastructure;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public enum EBulkTestSeverity : byte
{
    Normal = 1,
    Warning = 2,
    Error = 3
}

public enum EBulkTestCategory
{
    Read = 10,
    Write = 20
}

[TableLoader("npon_bulk_test_items")]
public record BulkTestDomain : BaseDomain
{
    [Field("id")] [Pk("id")] public Guid Id { get; set; }
    [Field("code")] public string? Code { get; set; }
    [Field("severity")] public EBulkTestSeverity Severity { get; set; }
    [Field("category")] public EBulkTestCategory Category { get; set; }
    [Field("opt_severity")] public EBulkTestSeverity? OptionalSeverity { get; set; }
    [Field("score")] public double Score { get; set; }
    [Field("is_active")] public bool IsActive { get; set; }
    [Field("created_at")] public DateTime CreatedAt { get; set; }

    protected override void FieldMapper() { }
}

[TableLoader("npon_pg_bulk_merge_test")]
public record PgBulkMergeDomain : BaseDomain
{
    [Field("id")] [Pk("id")] public Guid Id { get; set; }
    [Field("name")] public string? Name { get; set; }
    [Field("severity")] public int Severity { get; set; }
    [Field("score")] public double Score { get; set; }
    [Field("is_active")] public bool IsActive { get; set; }
    [Field("note")] public string? Note { get; set; }

    protected override void FieldMapper() { }
}

[TableLoader("npon_mysql_bulk_merge_test")]
public record MySqlBulkMergeDomain : BaseDomain
{
    [Field("id")] [Pk("id")] public string Id { get; set; } = string.Empty;
    [Field("name")] public string? Name { get; set; }
    [Field("severity")] public int Severity { get; set; }
    [Field("score")] public double Score { get; set; }
    [Field("is_active")] public bool IsActive { get; set; }

    protected override void FieldMapper() { }
}

[TableLoader("npon_ch_bulk_merge_test")]
public record ClickHouseBulkMergeDomain : BaseDomain
{
    [Field("id")] [Pk("id")] public Guid Id { get; set; }
    [Field("name")] public string? Name { get; set; }
    [Field("severity")] public EBulkTestSeverity Severity { get; set; }
    [Field("score")] public double Score { get; set; }
    [Field("version")] public long Version { get; set; }
    [Field("opt_ref")] public Guid? OptionalRef { get; set; }

    protected override void FieldMapper() { }
}

[Collection("DriverGcBenchmarks")]
public class MultiDbNativeBulkCopyTests(ITestOutputHelper output)
{
    #region 1. Shared Dynamic IL Emit Extractor & ObjectArrayDataReader Unit Tests

    [Fact]
    public void ILEmit_BulkDomainRowExtractor_ShouldExtractTypesEnumsNullablesAndPrimaryKeys_ZeroGcGen2()
    {
        var id1 = IndexerMode.CreateGuid();
        var id2 = IndexerMode.CreateGuid();
        var now = DateTime.UtcNow;

        var items = new List<BulkTestDomain>
        {
            new()
            {
                Id = id1,
                Code = "ALPHA",
                Severity = EBulkTestSeverity.Error,
                Category = EBulkTestCategory.Write,
                OptionalSeverity = EBulkTestSeverity.Warning,
                Score = 99.5,
                IsActive = true,
                CreatedAt = now
            },
            new()
            {
                Id = id2,
                Code = null,
                Severity = EBulkTestSeverity.Normal,
                Category = EBulkTestCategory.Read,
                OptionalSeverity = null,
                Score = 12.25,
                IsActive = false,
                CreatedAt = now
            }
        };

        // 1. Raw extraction with PK detection
        var (table, cols, pks, rows) = BulkDomainRowExtractor.ExtractWithKeys(
            items,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        Assert.Equal("npon_bulk_test_items", table);
        Assert.Equal(["id"], pks);
        Assert.Equal(8, cols.Length);
        Assert.Equal(2, rows.Length);

        // Enums must be boxed as their underlying integer type (byte / int)
        Assert.Equal(id1, rows[0][0]);
        Assert.Equal("ALPHA", rows[0][1]);
        Assert.IsType<byte>(rows[0][2]);
        Assert.Equal((byte)3, rows[0][2]);
        Assert.IsType<int>(rows[0][3]);
        Assert.Equal(20, rows[0][3]);
        Assert.IsType<byte>(rows[0][4]);
        Assert.Equal((byte)2, rows[0][4]);

        // Nullables preserved when coalesceNullStringsToEmpty = false
        Assert.Null(rows[1][1]);
        Assert.Null(rows[1][4]);

        // 2. ClickHouse string coalescing mode
        var (_, _, coalRows) = BulkDomainRowExtractor.Extract(
            items,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: true,
            pruneAllDefaultColumns: false);
        Assert.Equal(string.Empty, coalRows[1][1]);
        Assert.Null(coalRows[1][4]);

        // 3. Delegate caching verification (zero recompilation)
        var s1 = BulkDomainRowExtractor.GetOrCompileSchema(typeof(BulkTestDomain));
        var s2 = BulkDomainRowExtractor.GetOrCompileSchema(typeof(BulkTestDomain));
        Assert.Same(s1, s2);
        Assert.Same(s1.RowExtractor, s2.RowExtractor);

        // 4. 10,000-row extraction throughput + Zero GC Gen2 leak check
        var batch10k = new List<BulkTestDomain>(10_000);
        for (int i = 0; i < 10_000; i++)
        {
            batch10k.Add(new BulkTestDomain
            {
                Id = IndexerMode.CreateGuid(),
                Code = i % 5 == 0 ? null : $"CODE_{i}",
                Severity = (EBulkTestSeverity)((i % 3) + 1),
                Category = i % 2 == 0 ? EBulkTestCategory.Read : EBulkTestCategory.Write,
                OptionalSeverity = i % 2 == 0 ? EBulkTestSeverity.Warning : null,
                Score = i * 0.5,
                IsActive = (i & 1) == 0,
                CreatedAt = now
            });
        }

        // Warmup
        _ = BulkDomainRowExtractor.Extract(batch10k, isUseDefaultWhenNull: true, coalesceNullStringsToEmpty: true);

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        int gen2Before = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        var extracted = BulkDomainRowExtractor.Extract(batch10k, isUseDefaultWhenNull: true, coalesceNullStringsToEmpty: true);
        sw.Stop();

        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = 10_000 / Math.Max(0.0001, sw.Elapsed.TotalSeconds);
        output.WriteLine($"IL Emit BulkDomainRowExtractor: 10,000 rows in {sw.Elapsed.TotalMilliseconds:F2} ms ({opsPerSec:N0} rows/s), Gen2 delta={gen2Delta}");

        Assert.Equal(10_000, extracted.Rows.Length);
        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 50_000, $"Expected > 50,000 rows/s, actual {opsPerSec:N0}");
    }

    [Fact]
    public void ObjectArrayDataReader_ShouldStreamAllRowsAndConvertNullsToDBNull()
    {
        var g1 = IndexerMode.CreateGuid();
        var now = DateTime.UtcNow;
        string[] cols = ["id", "name", "count", "score", "flag", "created_at"];
        object?[][] rows =
        [
            [g1, "first", 42, 3.14, true, now],
            [Guid.Empty, null, 0, 0.0, false, now]
        ];

        using IDataReader reader = new ObjectArrayDataReader(cols, rows);
        Assert.Equal(6, reader.FieldCount);
        Assert.Equal("name", reader.GetName(1));
        Assert.Equal(2, reader.GetOrdinal("COUNT")); // case-insensitive
        Assert.False(reader.IsClosed);

        Assert.True(reader.Read());
        Assert.Equal(g1, reader.GetGuid(0));
        Assert.Equal("first", reader.GetString(1));
        Assert.Equal(42, reader.GetInt32(2));
        Assert.Equal(3.14, reader.GetDouble(3));
        Assert.True(reader.GetBoolean(4));
        Assert.False(reader.IsDBNull(1));

        var buf = new object[6];
        Assert.Equal(6, reader.GetValues(buf));
        Assert.Equal("first", buf[1]);

        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(1));
        Assert.Equal(DBNull.Value, reader.GetValue(1));
        Assert.Equal(DBNull.Value, reader["name"]);

        Assert.False(reader.Read());

        var schema = reader.GetSchemaTable();
        Assert.NotNull(schema);
        Assert.Equal(6, schema!.Rows.Count);

        reader.Close();
        Assert.True(reader.IsClosed);
        Assert.False(reader.Read());
    }

    #endregion

    #region 2. DuckDB Native Appender BulkInsert & BulkMerge (Always Runs In-Memory!)

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task DuckDb_NativeAppender_BulkInsert_And_BulkMerge_10000Rows_ShouldSucceed()
    {
        var pool = new ObjectPoolStore();
        await using var driver = new DuckDbDriver(new DuckDbConnectOptions(), pool);
        await driver.ConnectAsync(CancellationToken.None);

        var createRes = await driver.Execute(new NpOnDbCommand(
            EDb.DuckDb,
            """
            CREATE TABLE bulk_metrics (
                id BIGINT PRIMARY KEY,
                label VARCHAR,
                severity TINYINT,
                score DOUBLE,
                is_active BOOLEAN
            );
            """));
        Assert.True(createRes.Status);

        // 1. Native DuckDBAppender BulkInsert: 10,000 rows
        var insertRows = new object?[10_000][];
        for (int i = 0; i < 10_000; i++)
        {
            insertRows[i] = [(long)i, i % 10 == 0 ? null : $"row_{i}", (byte)((i % 3) + 1), i * 1.5, (i & 1) == 0];
        }

        var swInsert = Stopwatch.StartNew();
        var insertRes = await driver.BulkInsertAsync("bulk_metrics", insertRows);
        swInsert.Stop();
        Assert.True(insertRes.Status, "DuckDB BulkInsertAsync failed");

        // 2. Native DuckDBAppender BulkMerge (UPSERT): update 5,000 existing + insert 2,000 new
        var mergeRows = new object?[7_000][];
        for (int i = 0; i < 5_000; i++)
        {
            mergeRows[i] = [(long)i, $"updated_{i}", (byte)3, 999.5, true];
        }
        for (int i = 0; i < 2_000; i++)
        {
            long newId = 10_000 + i;
            mergeRows[5_000 + i] = [newId, $"new_{newId}", (byte)1, 77.7, false];
        }

        var swMerge = Stopwatch.StartNew();
        var mergeRes = await driver.BulkMergeAsync("bulk_metrics", mergeRows);
        swMerge.Stop();
        Assert.True(mergeRes.Status, "DuckDB BulkMergeAsync failed");

        // Verify exact row counts and updated values
        var verify = await driver.Execute(new NpOnDbCommand(
            EDb.DuckDb,
            """
            SELECT
                COUNT(*) AS total_cnt,
                COUNT(*) FILTER (WHERE label LIKE 'updated_%' AND score = 999.5) AS updated_cnt,
                COUNT(*) FILTER (WHERE label LIKE 'new_%' AND score = 77.7) AS inserted_cnt,
                COUNT(*) FILTER (WHERE label IS NULL) AS null_cnt
            FROM bulk_metrics;
            """));
        Assert.True(verify.Status);
        var table = Assert.IsAssignableFrom<INpOnTableWrapper>(verify);
        var row0 = table.RowWrappers[0]!.GetRowWrapper();

        long totalCnt = Convert.ToInt64(row0["total_cnt"].ValueAsObject);
        long updatedCnt = Convert.ToInt64(row0["updated_cnt"].ValueAsObject);
        long insertedCnt = Convert.ToInt64(row0["inserted_cnt"].ValueAsObject);
        long nullCnt = Convert.ToInt64(row0["null_cnt"].ValueAsObject);

        output.WriteLine($"DuckDB Native Appender: BulkInsert 10k={swInsert.ElapsedMilliseconds}ms, BulkMerge 7k={swMerge.ElapsedMilliseconds}ms | total={totalCnt}, updated={updatedCnt}, new={insertedCnt}, nulls={nullCnt}");

        Assert.Equal(12_000, totalCnt);
        Assert.Equal(5_000, updatedCnt);
        Assert.Equal(2_000, insertedCnt);
        Assert.Equal(500, nullCnt); // original 5000..9999 has 500 nulls (every 10th row)
    }

    #endregion

    #region 3. PostgreSQL Native Binary COPY & Atomic Binary MERGE (Live Local DB)

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task Postgres_NativeBinaryCopy_And_AtomicBinaryMerge_IncludingDuplicatePkDedup_ShouldSucceed()
    {
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync();
        string connStr = LiveTestEndpoints.PostgresVerifyConnStr;
        var wrapper = new PostgresFactoryWrapper(connStr, new ObjectPoolStore(), connectionNumber: 4, isUseCaching: false);

        var ping = await wrapper.ExecuteAsync("SELECT 1", []);
        Assert.True(ping?.Status == true, $"Postgres live bulk test unreachable: {ping?.ErrorMessage}");

        try
        {
            var ddl = await wrapper.ExecuteAsync("""
                DROP TABLE IF EXISTS npon_pg_bulk_merge_test;
                CREATE TABLE npon_pg_bulk_merge_test (
                    id uuid PRIMARY KEY,
                    name varchar(200),
                    severity int NOT NULL,
                    score double precision NOT NULL,
                    is_active boolean NOT NULL,
                    note text
                );
                """, []);
            Assert.True(ddl?.Status == true);

            // 1. BulkCopy<T> — 2,000 rows via NpgsqlBinaryImporter
            var ids = new Guid[2_550];
            for (int i = 0; i < ids.Length; i++) ids[i] = IndexerMode.CreateGuid();

            var batch2k = new List<PgBulkMergeDomain>(2_000);
            for (int i = 0; i < 2_000; i++)
            {
                batch2k.Add(new PgBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"pg_init_{i}",
                    Severity = (i % 3) + 1,
                    Score = i * 0.25,
                    IsActive = (i & 1) == 0,
                    Note = i % 10 == 0 ? null : $"note_{i}"
                });
            }

            var swCopy = Stopwatch.StartNew();
            var copyRes = await wrapper.BulkCopy(batch2k, isUseDefaultWhenNull: true);
            swCopy.Stop();
            Assert.True(copyRes?.Status == true, "Postgres BulkCopy<T> failed");

            // 2. Add<T> auto-bulk (>= 10 rows -> automatically routes through Binary COPY!)
            var autoAdd50 = new List<PgBulkMergeDomain>(50);
            for (int i = 2_000; i < 2_050; i++)
            {
                autoAdd50.Add(new PgBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"pg_autoadd_{i}",
                    Severity = 2,
                    Score = 50.0,
                    IsActive = true,
                    Note = null
                });
            }
            var autoAddRes = await wrapper.Add(autoAdd50, isUseDefaultWhenNull: true);
            Assert.True(autoAddRes?.Status == true, "Postgres auto-bulk Add<T> failed");

            // 3. Merge<T> auto-bulk (Staging + Binary COPY + ON CONFLICT DO UPDATE)
            //    Updates 1,000 existing rows + inserts 500 new rows + includes DUPLICATE PK in same batch (last-write-wins!)
            var mergeBatch = new List<PgBulkMergeDomain>(1_505);
            for (int i = 0; i < 1_000; i++)
            {
                mergeBatch.Add(new PgBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"pg_merged_v1_{i}",
                    Severity = 3,
                    Score = 888.8,
                    IsActive = true,
                    Note = "updated"
                });
            }
            // Intentional duplicate PKs for ids[0..4] — last row MUST win without throwing Postgres 21000!
            for (int i = 0; i < 5; i++)
            {
                mergeBatch.Add(new PgBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"pg_merged_FINAL_{i}",
                    Severity = 9,
                    Score = 999.9,
                    IsActive = false,
                    Note = "dedup_winner"
                });
            }
            for (int i = 2_050; i < 2_550; i++)
            {
                mergeBatch.Add(new PgBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"pg_merge_new_{i}",
                    Severity = 1,
                    Score = 111.1,
                    IsActive = true,
                    Note = null
                });
            }

            var swMerge = Stopwatch.StartNew();
            var mergeRes = await wrapper.Merge(mergeBatch, isUseDefaultWhenNull: true);
            swMerge.Stop();
            Assert.True(mergeRes?.Status == true, "Postgres atomic BulkMerge failed");

            // Verify exact counts & dedup winner values
            var check = await wrapper.ExecuteAsync("""
                SELECT
                    COUNT(*)::bigint AS total_cnt,
                    COUNT(*) FILTER (WHERE name LIKE 'pg_merged_v1_%' AND score = 888.8)::bigint AS updated_v1,
                    COUNT(*) FILTER (WHERE name LIKE 'pg_merged_FINAL_%' AND severity = 9 AND note = 'dedup_winner')::bigint AS dedup_winners,
                    COUNT(*) FILTER (WHERE name LIKE 'pg_merge_new_%' AND note IS NULL)::bigint AS new_inserts
                FROM npon_pg_bulk_merge_test;
                """, []);
            Assert.True(check?.Status == true);
            var row = ((INpOnTableWrapper)check!).RowWrappers[0]!.GetRowWrapper();

            long total = Convert.ToInt64(row["total_cnt"].ValueAsObject);
            long updatedV1 = Convert.ToInt64(row["updated_v1"].ValueAsObject);
            long dedupWinners = Convert.ToInt64(row["dedup_winners"].ValueAsObject);
            long newInserts = Convert.ToInt64(row["new_inserts"].ValueAsObject);

            output.WriteLine($"Postgres Native Binary: BulkCopy 2k={swCopy.ElapsedMilliseconds}ms, Atomic BinaryMerge 1.5k={swMerge.ElapsedMilliseconds}ms | total={total}, updated={updatedV1}, dedupWinners={dedupWinners}, new={newInserts}");

            Assert.Equal(2_550, total);
            Assert.Equal(995, updatedV1);
            Assert.Equal(5, dedupWinners);
            Assert.Equal(500, newInserts);
        }
        finally
        {
            await wrapper.ExecuteAsync("DROP TABLE IF EXISTS npon_pg_bulk_merge_test;", []);
        }
    }

    #endregion

    #region 4. MySQL Native MySqlBulkCopy & Atomic BulkMerge (Live Local DB)

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationMySql")]
    public async Task MySql_NativeBulkCopy_And_AtomicBulkMerge_ShouldSucceed()
    {
        string connStr = LiveTestEndpoints.MySqlConnStr;
        var wrapper = new MySqlFactoryWrapper(connStr, new ObjectPoolStore(), connectionNumber: 4, isUseCaching: false);

        var ping = await wrapper.ExecuteAsync("SELECT 1", []);
        Assert.True(ping?.Status == true, $"MySQL live bulk test unreachable: {ping?.ErrorMessage}");

        try
        {
            // Enable local_infile on local dev MySQL server so native MySqlBulkCopy runs directly
            await wrapper.ExecuteAsync("SET GLOBAL local_infile = 1;", []);

            var ddl = await wrapper.ExecuteAsync("""
                DROP TABLE IF EXISTS npon_mysql_bulk_merge_test;
                CREATE TABLE npon_mysql_bulk_merge_test (
                    id VARCHAR(36) PRIMARY KEY,
                    name VARCHAR(200) NULL,
                    severity INT NOT NULL,
                    score DOUBLE NOT NULL,
                    is_active TINYINT(1) NOT NULL
                );
                """, []);
            Assert.True(ddl?.Status == true);

            // 1. BulkCopy<T> — 1,000 rows via MySqlBulkCopy
            var ids = new string[1_500];
            for (int i = 0; i < ids.Length; i++) ids[i] = IndexerMode.CreateGuid().ToString();

            var batch1k = new List<MySqlBulkMergeDomain>(1_000);
            for (int i = 0; i < 1_000; i++)
            {
                batch1k.Add(new MySqlBulkMergeDomain
                {
                    Id = ids[i],
                    Name = i % 10 == 0 ? null : $"mysql_init_{i}",
                    Severity = (i % 3) + 1,
                    Score = i * 0.5,
                    IsActive = (i & 1) == 0
                });
            }

            var swCopy = Stopwatch.StartNew();
            var copyRes = await wrapper.BulkCopy(batch1k, isUseDefaultWhenNull: true);
            swCopy.Stop();
            Assert.True(copyRes?.Status == true, "MySQL BulkCopy<T> failed");

            // 2. Merge<T> auto-bulk (TEMPORARY TABLE + MySqlBulkCopy + ON DUPLICATE KEY UPDATE)
            //    Updates 500 existing rows + inserts 500 new rows
            var mergeBatch = new List<MySqlBulkMergeDomain>(1_000);
            for (int i = 0; i < 500; i++)
            {
                mergeBatch.Add(new MySqlBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"mysql_updated_{i}",
                    Severity = 9,
                    Score = 777.5,
                    IsActive = true
                });
            }
            for (int i = 1_000; i < 1_500; i++)
            {
                mergeBatch.Add(new MySqlBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"mysql_new_{i}",
                    Severity = 1,
                    Score = 123.5,
                    IsActive = false
                });
            }

            var swMerge = Stopwatch.StartNew();
            var mergeRes = await wrapper.Merge(mergeBatch, isUseDefaultWhenNull: true);
            swMerge.Stop();
            Assert.True(mergeRes?.Status == true, "MySQL BulkMerge<T> failed");

            var check = await wrapper.ExecuteAsync("""
                SELECT
                    COUNT(*) AS total_cnt,
                    SUM(CASE WHEN name LIKE 'mysql_updated_%' AND severity = 9 THEN 1 ELSE 0 END) AS updated_cnt,
                    SUM(CASE WHEN name LIKE 'mysql_new_%' AND score = 123.5 THEN 1 ELSE 0 END) AS new_cnt
                FROM npon_mysql_bulk_merge_test;
                """, []);
            Assert.True(check?.Status == true);
            var row = ((INpOnTableWrapper)check!).RowWrappers[0]!.GetRowWrapper();

            long total = Convert.ToInt64(row["total_cnt"].ValueAsObject);
            long updated = Convert.ToInt64(row["updated_cnt"].ValueAsObject);
            long inserted = Convert.ToInt64(row["new_cnt"].ValueAsObject);

            output.WriteLine($"MySQL Native MySqlBulkCopy: BulkCopy 1k={swCopy.ElapsedMilliseconds}ms, Atomic BulkMerge 1k={swMerge.ElapsedMilliseconds}ms | total={total}, updated={updated}, new={inserted}");

            Assert.Equal(1_500, total);
            Assert.Equal(500, updated);
            Assert.Equal(500, inserted);
        }
        finally
        {
            await wrapper.ExecuteAsync("DROP TABLE IF EXISTS npon_mysql_bulk_merge_test;", []);
        }
    }

    #endregion

    #region 5. ClickHouse Native RowBinary ClickHouseBulkCopy & ReplacingMergeTree Merge (Live Local DB)

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationClickHouse")]
    public async Task ClickHouse_NativeRowBinaryBulkCopy_And_BulkMerge_ShouldSucceed()
    {
        string connStr = LiveTestEndpoints.ClickHouseConnStr;
        var wrapper = new ClickHouseFactoryWrapper(connStr, new ObjectPoolStore(), connectionNumber: 4, isUseCaching: false);

        var ping = await wrapper.ExecuteAsync("SELECT 1", []);
        Assert.True(ping?.Status == true, $"ClickHouse live bulk test unreachable: {ping?.ErrorMessage}");

        try
        {
            await wrapper.ExecuteAsync("DROP TABLE IF EXISTS npon_ch_bulk_merge_test;", []);
            var ddl = await wrapper.ExecuteAsync("""
                CREATE TABLE npon_ch_bulk_merge_test (
                    id UUID,
                    name String,
                    severity UInt8,
                    score Float64,
                    version Int64,
                    opt_ref Nullable(UUID)
                ) ENGINE = ReplacingMergeTree(version)
                ORDER BY id;
                """, []);
            Assert.True(ddl?.Status == true);
            await wrapper.ExecuteAsync("SYSTEM STOP MERGES np_on_db.npon_ch_bulk_merge_test;", []);

            var ids = new Guid[1_500];
            for (int i = 0; i < ids.Length; i++) ids[i] = IndexerMode.CreateGuid();

            // 1. BulkCopy<T> — 1,000 rows via RowBinary ClickHouseBulkCopy (including null string & Nullable<Guid>)
            var batch1k = new List<ClickHouseBulkMergeDomain>(1_000);
            for (int i = 0; i < 1_000; i++)
            {
                batch1k.Add(new ClickHouseBulkMergeDomain
                {
                    Id = ids[i],
                    Name = i % 10 == 0 ? null : $"ch_v1_{i}",
                    Severity = (EBulkTestSeverity)((i % 3) + 1),
                    Score = i * 1.0,
                    Version = 1,
                    OptionalRef = i % 2 == 0 ? ids[i] : null
                });
            }

            var swCopy = Stopwatch.StartNew();
            var copyRes = await wrapper.BulkCopy(batch1k);
            swCopy.Stop();
            Assert.True(copyRes?.Status == true, "ClickHouse BulkCopy<T> failed");

            // 2. BulkMerge<T> — update 500 rows (version=2) + insert 500 new rows (version=1)
            var mergeBatch = new List<ClickHouseBulkMergeDomain>(1_000);
            for (int i = 0; i < 500; i++)
            {
                mergeBatch.Add(new ClickHouseBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"ch_v2_{i}",
                    Severity = EBulkTestSeverity.Error,
                    Score = 999.0,
                    Version = 2,
                    OptionalRef = null
                });
            }
            for (int i = 1_000; i < 1_500; i++)
            {
                mergeBatch.Add(new ClickHouseBulkMergeDomain
                {
                    Id = ids[i],
                    Name = $"ch_new_{i}",
                    Severity = EBulkTestSeverity.Normal,
                    Score = 55.5,
                    Version = 1,
                    OptionalRef = ids[i]
                });
            }

            var swMerge = Stopwatch.StartNew();
            var mergeRes = await wrapper.Merge(mergeBatch);
            swMerge.Stop();
            Assert.True(mergeRes?.Status == true, "ClickHouse BulkMerge<T> failed");

            var rawCheck = await wrapper.ExecuteAsync("SELECT count() AS raw_cnt FROM npon_ch_bulk_merge_test;", []);
            Assert.True(rawCheck?.Status == true);
            long rawCnt = Convert.ToInt64(((INpOnTableWrapper)rawCheck!).RowWrappers[0]!.GetRowWrapper()["raw_cnt"].ValueAsObject);
            Assert.True(rawCnt >= 2_000, $"Expected unmerged ClickHouse parts >= 2,000 while merges stopped, got {rawCnt}");

            var check = await wrapper.ExecuteAsync("""
                SELECT
                    count() AS total_cnt,
                    countIf(version = 2 AND score = 999.0) AS updated_cnt,
                    countIf(name LIKE 'ch_new_%') AS new_cnt
                FROM npon_ch_bulk_merge_test FINAL;
                """, []);
            Assert.True(check?.Status == true);
            var row = ((INpOnTableWrapper)check!).RowWrappers[0]!.GetRowWrapper();

            long total = Convert.ToInt64(row["total_cnt"].ValueAsObject);
            long updated = Convert.ToInt64(row["updated_cnt"].ValueAsObject);
            long inserted = Convert.ToInt64(row["new_cnt"].ValueAsObject);

            output.WriteLine($"ClickHouse RowBinary BulkCopy: BulkCopy 1k={swCopy.ElapsedMilliseconds}ms, Merge 1k={swMerge.ElapsedMilliseconds}ms | raw={rawCnt}, total(FINAL)={total}, updated={updated}, new={inserted}");

            Assert.Equal(1_500, total);
            Assert.Equal(500, updated);
            Assert.Equal(500, inserted);
        }
        finally
        {
            await wrapper.ExecuteAsync("SYSTEM START MERGES np_on_db.npon_ch_bulk_merge_test;", []);
            await wrapper.ExecuteAsync("DROP TABLE IF EXISTS npon_ch_bulk_merge_test;", []);
        }
    }

    #endregion

    #region 6. Driver & Factory Contract + Guard Verification (MSSQL, YugaByteDB, Cassandra/ScyllaDB, Postgres, MySQL, ClickHouse)

    [Fact]
    public async Task AllDbDrivers_BulkCopyAndBulkMerge_EmptyInputGuards_And_FactoryContracts_ShouldBeValid()
    {
        // Guard checks on empty batches (must return fail result cleanly without attempting network I/O)
        await using var pgDriver = new PostgresDriver(new PostgresConnectOption().SetConnectionString("Host=localhost;Port=5432;"));
        Assert.False((await pgDriver.BinaryCopyAsync("t", ["id"], Array.Empty<object?[]>(), CancellationToken.None)).Status);
        Assert.False((await pgDriver.BinaryMergeAsync("t", ["id"], ["id"], Array.Empty<object?[]>())).Status);
        Assert.False((await pgDriver.BinaryMergeAsync("t", ["id"], Array.Empty<string>(), [[1]])).Status);

        await using var ybDriver = new YugaByteDriver(new YugaByteConnectOption().SetConnectionString("Host=localhost;Port=5433;"));
        Assert.False((await ybDriver.BinaryCopyAsync("t", ["id"], Array.Empty<object?[]>(), CancellationToken.None)).Status);
        Assert.False((await ybDriver.BinaryMergeAsync("t", ["id"], ["id"], Array.Empty<object?[]>())).Status);

        await using var mssqlDriver = new MssqlDriver(new MssqlConnectOption().SetConnectionString("Server=localhost;Database=master;"));
        Assert.False((await mssqlDriver.BulkCopyAsync("t", ["id"], Array.Empty<object?[]>())).Status);
        Assert.False((await mssqlDriver.BulkMergeAsync("t", ["id"], ["id"], Array.Empty<object?[]>())).Status);
        Assert.False((await mssqlDriver.BulkMergeAsync("t", ["id"], Array.Empty<string>(), [[1]])).Status);

        await using var mysqlDriver = new MySqlDriver(new MySqlConnectOption().SetConnectionString("Server=localhost;Database=test;"));
        Assert.False((await mysqlDriver.BulkCopyAsync("t", ["id"], Array.Empty<object?[]>())).Status);
        Assert.False((await mysqlDriver.BulkMergeAsync("t", ["id"], ["id"], Array.Empty<object?[]>())).Status);

        var cassOpt = new CassandraConnectOption();
        cassOpt.SetKeyspace("ks");
        await using var cassDriver = new CassandraDriver(cassOpt);
        Assert.False((await cassDriver.BulkInsertAsync("t", ["id"], Array.Empty<object?[]>())).Status);

        await using var duckDriver = new DuckDbDriver(new DuckDbConnectOptions());
        Assert.False((await duckDriver.BulkInsertAsync("t", Array.Empty<object?[]>())).Status);
        Assert.False((await duckDriver.BulkMergeAsync("t", Array.Empty<object?[]>())).Status);

        // Verify all 8 Factory Wrapper interfaces inherit IBulkCapableFactoryWrapper and expose BulkCopy<T>, BulkCopy(INpOnTableWrapper), and BulkMerge<T>
        Type[] factoryInterfaces =
        [
            typeof(IClickHouseFactoryWrapper),
            typeof(IPostgresFactoryWrapper),
            typeof(IYugaByteFactoryWrapper),
            typeof(IMssqlFactoryWrapper),
            typeof(IMySqlFactoryWrapper),
            typeof(ICassandraFactoryWrapper),
            typeof(IDuckDbFactoryWrapper),
            typeof(IMongoDbFactoryWrapper)
        ];

        foreach (var iface in factoryInterfaces)
        {
            Assert.True(typeof(IBulkCapableFactoryWrapper).IsAssignableFrom(iface), $"{iface.Name} must inherit IBulkCapableFactoryWrapper.");
            var allMethods = iface.GetMethods().Concat(iface.GetInterfaces().SelectMany(i => i.GetMethods())).ToArray();
            Assert.Contains(allMethods, m => m.Name == "BulkCopy" && m.IsGenericMethod);
            Assert.Contains(allMethods, m => m.Name == "BulkCopy" && !m.IsGenericMethod);
            Assert.Contains(allMethods, m => m.Name == "BulkMerge" && m.IsGenericMethod);
        }

        // Verify all 8 concrete FactoryWrapper implementations implement ISagaMergeCapableWrapper (IBulkCapableFactoryWrapper + ISagaDbAdapter)
        Type[] factoryClasses =
        [
            typeof(ClickHouseFactoryWrapper),
            typeof(PostgresFactoryWrapper),
            typeof(YugaByteFactoryWrapper),
            typeof(MssqlFactoryWrapper),
            typeof(MySqlFactoryWrapper),
            typeof(CassandraFactoryWrapper),
            typeof(DuckDbFactoryWrapper),
            typeof(MongoDbFactoryWrapper)
        ];

        foreach (var cls in factoryClasses)
        {
            Assert.True(typeof(ISagaMergeCapableWrapper).IsAssignableFrom(cls), $"{cls.Name} must implement ISagaMergeCapableWrapper.");
        }
    }

    [Fact]
    public void ILEmit_BulkDomainRowExtractor_ExtractPooled_And_Pruned_ShouldAchieveZeroGcGen2()
    {
        var now = DateTime.UtcNow;
        var batch = new List<BulkTestDomain>(10_000);
        for (int i = 0; i < 10_000; i++)
        {
            batch.Add(new BulkTestDomain
            {
                Id = IndexerMode.CreateGuid(),
                Code = null, // all-null/default column so pruneAllDefaultColumns prunes "code"
                Severity = (EBulkTestSeverity)((i % 3) + 1),
                Category = i % 2 == 0 ? EBulkTestCategory.Read : EBulkTestCategory.Write,
                OptionalSeverity = i % 2 == 0 ? EBulkTestSeverity.Warning : null,
                Score = i * 0.25,
                IsActive = (i & 1) == 0,
                CreatedAt = now
            });
        }

        // Warmup
        using (var warm = BulkDomainRowExtractor.ExtractWithKeysPooled(
                   batch, isUseDefaultWhenNull: false, coalesceNullStringsToEmpty: false, pruneAllDefaultColumns: true))
        {
            Assert.DoesNotContain("code", warm.ColumnNames);
            Assert.Equal(7, warm.ColumnNames.Length);
            Assert.Equal(["id"], warm.PrimaryKeyColumns);
            Assert.Equal(10_000, warm.RowCount);
            Assert.IsType<byte>(warm.Rows[0][1]); // severity
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        int gen2Before = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        using (var pooled = BulkDomainRowExtractor.ExtractPooled(
                   batch, isUseDefaultWhenNull: true, coalesceNullStringsToEmpty: true, pruneAllDefaultColumns: false))
        {
            Assert.Equal(8, pooled.ColumnNames.Length);
            Assert.Equal(10_000, pooled.RowCount);
            Assert.Equal(string.Empty, pooled.Rows[0][1]);
        }
        sw.Stop();

        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = 10_000 / Math.Max(0.0001, sw.Elapsed.TotalSeconds);
        output.WriteLine($"Pooled BulkDomainRowExtractor: 10,000 rows in {sw.Elapsed.TotalMilliseconds:F2} ms ({opsPerSec:N0} rows/s), Gen2 delta={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 50_000, $"Expected > 50,000 rows/s, actual {opsPerSec:N0}");
    }

    #endregion
}
