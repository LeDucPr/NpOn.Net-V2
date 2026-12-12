using System.Diagnostics;
using System.Numerics;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Results;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region DuckDB Test Models

public enum EDuckDbTestStatus : byte
{
    Pending = 0,
    Ready = 1,
    Archived = 2
}

public class DuckDbOlapPayloadDto
{
    public string Modality { get; set; } = string.Empty;
    public int SliceCount { get; set; }
}

public sealed record DuckDbAllTypesRModel : NpOnBaseGrpcObject
{
    public sbyte ColInt8 { get; set; }
    public short ColInt16 { get; set; }
    public int ColInt32 { get; set; }
    public long ColInt64 { get; set; }
    public byte ColUInt8 { get; set; }
    public ushort ColUInt16 { get; set; }
    public uint ColUInt32 { get; set; }
    public ulong ColUInt64 { get; set; }
    public float ColFloat32 { get; set; }
    public double ColFloat64 { get; set; }
    public decimal ColDecimal { get; set; }
    public bool ColBool { get; set; }
    public string? ColString { get; set; }
    public Guid ColUuid { get; set; }
    public DateTime ColTimestamp { get; set; }
    public DateOnly ColDate { get; set; }
    public TimeOnly ColTime { get; set; }
    public byte[]? ColBytes { get; set; }
    public EDuckDbTestStatus ColEnum { get; set; }
    public int? ColNullableInt { get; set; }
    public DuckDbOlapPayloadDto? ColJson { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public DuckDbAllTypesRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(ColInt8)] = "col_int8";
        FieldMap[nameof(ColInt16)] = "col_int16";
        FieldMap[nameof(ColInt32)] = "col_int32";
        FieldMap[nameof(ColInt64)] = "col_int64";
        FieldMap[nameof(ColUInt8)] = "col_uint8";
        FieldMap[nameof(ColUInt16)] = "col_uint16";
        FieldMap[nameof(ColUInt32)] = "col_uint32";
        FieldMap[nameof(ColUInt64)] = "col_uint64";
        FieldMap[nameof(ColFloat32)] = "col_float32";
        FieldMap[nameof(ColFloat64)] = "col_float64";
        FieldMap[nameof(ColDecimal)] = "col_decimal";
        FieldMap[nameof(ColBool)] = "col_bool";
        FieldMap[nameof(ColString)] = "col_string";
        FieldMap[nameof(ColUuid)] = "col_uuid";
        FieldMap[nameof(ColTimestamp)] = "col_timestamp";
        FieldMap[nameof(ColDate)] = "col_date";
        FieldMap[nameof(ColTime)] = "col_time";
        FieldMap[nameof(ColBytes)] = "col_bytes";
        FieldMap[nameof(ColEnum)] = "col_enum";
        FieldMap[nameof(ColNullableInt)] = "col_nullable_int";
        FieldMap[nameof(ColJson)] = "col_json";
    }
}

public sealed record DuckDbParquetRowRModel : NpOnBaseGrpcObject
{
    public int PatientId { get; set; }
    public string? MetricName { get; set; }
    public double MetricValue { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public DuckDbParquetRowRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(PatientId)] = "patient_id";
        FieldMap[nameof(MetricName)] = "metric_name";
        FieldMap[nameof(MetricValue)] = "metric_value";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
[Trait("Category", "IntegrationInProc")]
public class DuckDbDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void DuckDb_EnumAndOptions_S3HttpfsIcebergSetup_ShouldGenerateAndValidate()
    {
        Assert.Equal(EDbLanguage.Sql, EDb.DuckDb.ChooseLanguage());
        Assert.True(EDb.DuckDb.IsValid());

        var opt = new DuckDbConnectOptions()
            .SetThreads(4)
            .SetMemoryLimit("2GB")
            .SetS3Config("minio.internal:9000", "ak_test", "sk_test", "us-east-1", useSsl: true, urlStyle: "path")
            .SetIcebergEnabled(true);
        opt.SetConnectionString("DataSource=:memory:");

        Assert.True(opt.IsConnectValid());
        var stmts = opt.BuildExtensionSetupStatements();
        Assert.Contains("SET threads=4;", stmts);
        Assert.Contains("SET memory_limit='2GB';", stmts);
        Assert.Contains("INSTALL httpfs;", stmts);
        Assert.Contains("LOAD httpfs;", stmts);
        Assert.Contains("INSTALL iceberg;", stmts);
        Assert.Contains("LOAD iceberg;", stmts);
        Assert.Contains("SET s3_endpoint='minio.internal:9000';", stmts);
        Assert.Contains("SET s3_url_style='path';", stmts);

        Assert.Throws<ArgumentException>(() => opt.SetMemoryLimit("2GB; DROP TABLE x;"));
    }

    [Fact]
    public async Task DuckDb_InMemory_AllDataTypes_And_HugeInt_ShouldMapCleanly()
    {
        var opt = new DuckDbConnectOptions();
        opt.SetConnectionString("DataSource=:memory:");
        var pool = new ObjectPoolStore();

        await using var driver = new DuckDbDriver(opt, pool);
        await driver.ConnectAsync(CancellationToken.None);
        Assert.True(driver.IsValidSession);

        var createSql = """
            CREATE TABLE olap_all_types (
                col_int8 TINYINT,
                col_int16 SMALLINT,
                col_int32 INTEGER,
                col_int64 BIGINT,
                col_uint8 UTINYINT,
                col_uint16 USMALLINT,
                col_uint32 UINTEGER,
                col_uint64 UBIGINT,
                col_float32 FLOAT,
                col_float64 DOUBLE,
                col_decimal DECIMAL(18, 2),
                col_bool BOOLEAN,
                col_string VARCHAR,
                col_uuid UUID,
                col_timestamp TIMESTAMP,
                col_date DATE,
                col_time TIME,
                col_bytes BLOB,
                col_enum UTINYINT,
                col_nullable_int INTEGER,
                col_json VARCHAR
            );
            """;

        var createRes = await driver.Execute(new NpOnDbCommand(EDb.DuckDb, createSql));
        Assert.True(createRes.Status);

        var guid = Guid.CreateVersion7();
        var ts = new DateTime(2026, 6, 15, 14, 30, 45, DateTimeKind.Utc);
        var dateOnly = new DateOnly(2026, 6, 15);
        var timeOnly = new TimeOnly(14, 30, 45);
        var bytes = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE };
        var payload = new DuckDbOlapPayloadDto { Modality = "CT", SliceCount = 256 };

        var insertSql = """
            INSERT INTO olap_all_types VALUES (
                $p1, $p2, $p3, $p4, $p5, $p6, $p7, $p8, $p9, $p10,
                $p11, $p12, $p13, $p14, $p15, $p16, $p17, $p18, $p19, $p20, $p21
            );
            """;

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam { ParamName = "p1", ParamValue = (sbyte)-12 },
            new NpOnDbCommandParam { ParamName = "p2", ParamValue = (short)-3200 },
            new NpOnDbCommandParam { ParamName = "p3", ParamValue = 42000 },
            new NpOnDbCommandParam { ParamName = "p4", ParamValue = 9_000_000_000L },
            new NpOnDbCommandParam { ParamName = "p5", ParamValue = (byte)200 },
            new NpOnDbCommandParam { ParamName = "p6", ParamValue = (ushort)50000 },
            new NpOnDbCommandParam { ParamName = "p7", ParamValue = 3_000_000_000u },
            new NpOnDbCommandParam { ParamName = "p8", ParamValue = 15_000_000_000_000_000_000ul },
            new NpOnDbCommandParam { ParamName = "p9", ParamValue = 1.5f },
            new NpOnDbCommandParam { ParamName = "p10", ParamValue = 2.718281828 },
            new NpOnDbCommandParam { ParamName = "p11", ParamValue = 12345.67m },
            new NpOnDbCommandParam { ParamName = "p12", ParamValue = true },
            new NpOnDbCommandParam { ParamName = "p13", ParamValue = "duckdb_olap_ok" },
            new NpOnDbCommandParam { ParamName = "p14", ParamValue = guid },
            new NpOnDbCommandParam { ParamName = "p15", ParamValue = ts },
            new NpOnDbCommandParam { ParamName = "p16", ParamValue = dateOnly },
            new NpOnDbCommandParam { ParamName = "p17", ParamValue = timeOnly },
            new NpOnDbCommandParam { ParamName = "p18", ParamValue = bytes },
            new NpOnDbCommandParam { ParamName = "p19", ParamValue = EDuckDbTestStatus.Archived },
            new NpOnDbCommandParam { ParamName = "p20", ParamValue = null },
            new NpOnDbCommandParam { ParamName = "p21", ParamValue = payload }
        };

        var insertRes = await driver.Execute(new NpOnDbCommand(EDb.DuckDb, insertSql, parameters));
        Assert.True(insertRes.Status);

        var rows = await driver.QueryAsync<DuckDbAllTypesRModel>(
            new NpOnDbCommand(EDb.DuckDb, "SELECT * FROM olap_all_types;"));

        Assert.Single(rows);
        var m = rows[0];
        Assert.Equal((sbyte)-12, m.ColInt8);
        Assert.Equal((short)-3200, m.ColInt16);
        Assert.Equal(42000, m.ColInt32);
        Assert.Equal(9_000_000_000L, m.ColInt64);
        Assert.Equal((byte)200, m.ColUInt8);
        Assert.Equal((ushort)50000, m.ColUInt16);
        Assert.Equal(3_000_000_000u, m.ColUInt32);
        Assert.Equal(15_000_000_000_000_000_000ul, m.ColUInt64);
        Assert.Equal(1.5f, m.ColFloat32);
        Assert.Equal(2.718281828, m.ColFloat64, 6);
        Assert.Equal(12345.67m, m.ColDecimal);
        Assert.True(m.ColBool);
        Assert.Equal("duckdb_olap_ok", m.ColString);
        Assert.Equal(guid, m.ColUuid);
        Assert.Equal(ts, DateTime.SpecifyKind(m.ColTimestamp, DateTimeKind.Utc));
        Assert.Equal(dateOnly, m.ColDate);
        Assert.Equal(timeOnly, m.ColTime);
        Assert.Equal(bytes, m.ColBytes);
        Assert.Equal(EDuckDbTestStatus.Archived, m.ColEnum);
        Assert.Null(m.ColNullableInt);
        Assert.NotNull(m.ColJson);
        Assert.Equal("CT", m.ColJson!.Modality);
        Assert.Equal(256, m.ColJson.SliceCount);

        // Verify HugeInt (INT128) & LIST/STRUCT/MAP query execution
        var complexRes = (DuckDbResultSetWrapper)await driver.Execute(new NpOnDbCommand(
            EDb.DuckDb,
            "SELECT CAST(170141183460469231731687303715884105727 AS HUGEINT) AS h, [1, 2, 3] AS lst, {'a': 10, 'b': 'x'} AS st;"));
        Assert.True(complexRes.Status);
        var cellHuge = complexRes.RowWrappers[0]!.GetRowWrapper()["h"].ValueAsObject;
        Assert.Equal(BigInteger.Parse("170141183460469231731687303715884105727"), DuckDbUtils.ConvertDbValue(cellHuge, typeof(BigInteger)));
    }

    [Fact]
    public async Task DuckDb_ParquetWriteAndRead_RoundTrip_ShouldPreserveRows()
    {
        var parquetPath = Path.Combine(Path.GetTempPath(), $"npon_duckdb_{Guid.NewGuid():N}.parquet");
        try
        {
            var opt = new DuckDbConnectOptions();
            opt.SetConnectionString("DataSource=:memory:");

            await using var driver = new DuckDbDriver(opt);
            await driver.ConnectAsync(CancellationToken.None);

            var escapedPath = parquetPath.Replace("'", "''");
            var writeSql = $"""
                COPY (
                    SELECT 101 AS patient_id, 'SpO2' AS metric_name, CAST(98.5 AS DOUBLE) AS metric_value
                    UNION ALL
                    SELECT 102 AS patient_id, 'HR' AS metric_name, CAST(74.0 AS DOUBLE) AS metric_value
                ) TO '{escapedPath}' (FORMAT PARQUET);
                """;

            var writeRes = await driver.Execute(new NpOnDbCommand(EDb.DuckDb, writeSql));
            Assert.True(writeRes.Status);
            Assert.True(File.Exists(parquetPath));

            var readRows = await driver.QueryAsync<DuckDbParquetRowRModel>(
                new NpOnDbCommand(EDb.DuckDb, $"SELECT patient_id, metric_name, metric_value FROM read_parquet('{escapedPath}') ORDER BY patient_id;"));

            Assert.Equal(2, readRows.Count);
            Assert.Equal(101, readRows[0].PatientId);
            Assert.Equal("SpO2", readRows[0].MetricName);
            Assert.Equal(98.5, readRows[0].MetricValue, 3);
            Assert.Equal(102, readRows[1].PatientId);
            Assert.Equal("HR", readRows[1].MetricName);
            Assert.Equal(74.0, readRows[1].MetricValue, 3);
        }
        finally
        {
            if (File.Exists(parquetPath)) File.Delete(parquetPath);
        }
    }

    [Fact]
    public void DuckDb_DynamicILEmit_DelegateCaching_And_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.CreateVersion7();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_uuid"] = new("col_uuid", typeof(Guid), "UUID", true),
            ["col_string"] = new("col_string", typeof(string), "VARCHAR", false),
            ["col_int32"] = new("col_int32", typeof(int), "INTEGER", false),
            ["col_bool"] = new("col_bool", typeof(bool), "BOOLEAN", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_uuid"] = 0, ["col_string"] = 1, ["col_int32"] = 2, ["col_bool"] = 3
        };

        var mapper1 = DuckDbMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var mapper2 = DuckDbMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        Assert.Same(mapper1, mapper2);

        var rowWrapper = new DuckDbRowWrapper(new object[] { guid, "olap_bench", 777, true }, mapper1);
        var table = new DuckDbBenchmarkTableWrapper([rowWrapper]);

        for (int i = 0; i < 100; i++)
            _ = table.ToList<DuckDbAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<DuckDbAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColUuid != guid)
                throw new InvalidOperationException("DuckDB benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] DuckDB IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }

    private sealed class DuckDbBenchmarkTableWrapper : NpOnWrapperResult, INpOnTableWrapper
    {
        private readonly Dictionary<int, INpOnRowWrapper?> _rows = new();
        public DuckDbBenchmarkTableWrapper(IEnumerable<INpOnRowWrapper> rows)
        {
            int idx = 0;
            foreach (var r in rows) _rows[idx++] = r;
            SetSuccess();
        }
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rows;
        public INpOnCollectionWrapper CollectionWrappers => throw new NotImplementedException();
    }
}
