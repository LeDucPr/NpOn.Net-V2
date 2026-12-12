using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Results;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region SQLite Test Models

public enum ESqliteTestStatus : byte
{
    Inactive = 0,
    Active = 1,
    Synced = 2
}

public class SqliteEdgePayloadDto
{
    public string DeviceCode { get; set; } = string.Empty;
    public int BatteryPct { get; set; }
    public List<string> Tags { get; set; } = new();
}

public sealed record SqliteAllTypesRModel : NpOnBaseGrpcObject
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
    public char ColChar { get; set; }
    public Guid ColUuid { get; set; }
    public DateTime ColDateTime { get; set; }
    public DateTimeOffset ColDateTimeOffset { get; set; }
    public DateOnly ColDate { get; set; }
    public TimeOnly ColTime { get; set; }
    public TimeSpan ColDuration { get; set; }
    public byte[]? ColBytes { get; set; }
    public ESqliteTestStatus ColEnum { get; set; }
    public int? ColNullableInt { get; set; }
    public Guid? ColNullableGuid { get; set; }
    public SqliteEdgePayloadDto? ColJson { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public SqliteAllTypesRModel()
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
        FieldMap[nameof(ColChar)] = "col_char";
        FieldMap[nameof(ColUuid)] = "col_uuid";
        FieldMap[nameof(ColDateTime)] = "col_datetime";
        FieldMap[nameof(ColDateTimeOffset)] = "col_datetime_offset";
        FieldMap[nameof(ColDate)] = "col_date";
        FieldMap[nameof(ColTime)] = "col_time";
        FieldMap[nameof(ColDuration)] = "col_duration";
        FieldMap[nameof(ColBytes)] = "col_bytes";
        FieldMap[nameof(ColEnum)] = "col_enum";
        FieldMap[nameof(ColNullableInt)] = "col_nullable_int";
        FieldMap[nameof(ColNullableGuid)] = "col_nullable_guid";
        FieldMap[nameof(ColJson)] = "col_json";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
[Trait("Category", "IntegrationInProc")]
public class SqliteDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void Sqlite_EnumAndConnectOptions_ShouldValidateWalPragmas()
    {
        Assert.Equal(EDbLanguage.Sql, EDb.Sqlite.ChooseLanguage());
        Assert.True(EDb.Sqlite.IsValid());

        var invalidOpt = new SqliteConnectOptions();
        Assert.False(invalidOpt.IsConnectValid());

        var fileOpt = new SqliteConnectOptions()
            .SetJournalMode(ESqliteJournalMode.Wal)
            .SetSynchronousMode(ESqliteSynchronousMode.Normal)
            .SetBusyTimeoutMs(7500)
            .SetForeignKeys(true)
            .SetCacheSizeKb(8192);
        fileOpt.SetConnectionString("Data Source=/tmp/edge_test.db");

        Assert.True(fileOpt.IsConnectValid());
        Assert.False(fileOpt.IsInMemory);

        var pragmas = fileOpt.BuildPragmaStatements();
        Assert.Contains("PRAGMA journal_mode=WAL;", pragmas);
        Assert.Contains("PRAGMA synchronous=NORMAL;", pragmas);
        Assert.Contains("PRAGMA busy_timeout=7500;", pragmas);
        Assert.Contains("PRAGMA foreign_keys=ON;", pragmas);
    }

    [Fact]
    public async Task Sqlite_InMemory_AllDataTypes_CrudAndDynamicILEmitMapping_ShouldPreserveEveryField()
    {
        var opt = new SqliteConnectOptions();
        opt.SetConnectionString("Data Source=:memory:");
        var pool = new ObjectPoolStore();

        await using var driver = new SqliteDriver(opt, pool);
        await driver.ConnectAsync(CancellationToken.None);
        Assert.True(driver.IsValidSession);

        var createSql = """
            CREATE TABLE edge_all_types (
                col_int8 INTEGER,
                col_int16 INTEGER,
                col_int32 INTEGER,
                col_int64 INTEGER,
                col_uint8 INTEGER,
                col_uint16 INTEGER,
                col_uint32 INTEGER,
                col_uint64 TEXT,
                col_float32 REAL,
                col_float64 REAL,
                col_decimal TEXT,
                col_bool INTEGER,
                col_string TEXT,
                col_char TEXT,
                col_uuid TEXT,
                col_datetime TEXT,
                col_datetime_offset TEXT,
                col_date TEXT,
                col_time TEXT,
                col_duration TEXT,
                col_bytes BLOB,
                col_enum INTEGER,
                col_nullable_int INTEGER NULL,
                col_nullable_guid TEXT NULL,
                col_json TEXT
            );
            """;

        var createRes = await driver.Execute(new NpOnDbCommand(EDb.Sqlite, createSql));
        Assert.True(createRes.Status);

        var guid = Guid.CreateVersion7();
        var utcNow = new DateTime(2026, 6, 15, 14, 30, 45, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 6, 15, 14, 30, 45, TimeSpan.FromHours(7));
        var dateOnly = new DateOnly(2026, 6, 15);
        var timeOnly = new TimeOnly(14, 30, 45);
        var duration = TimeSpan.FromMinutes(95);
        var bytes = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01 };
        var payload = new SqliteEdgePayloadDto { DeviceCode = "ECG-01", BatteryPct = 92, Tags = ["icu", "ble"] };

        var insertSql = """
            INSERT INTO edge_all_types VALUES (
                @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10,
                @p11, @p12, @p13, @p14, @p15, @p16, @p17, @p18, @p19, @p20,
                @p21, @p22, @p23, @p24, @p25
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
            new NpOnDbCommandParam { ParamName = "p11", ParamValue = 999.95m },
            new NpOnDbCommandParam { ParamName = "p12", ParamValue = true },
            new NpOnDbCommandParam { ParamName = "p13", ParamValue = "sqlite_edge_ok" },
            new NpOnDbCommandParam { ParamName = "p14", ParamValue = 'Z' },
            new NpOnDbCommandParam { ParamName = "p15", ParamValue = guid },
            new NpOnDbCommandParam { ParamName = "p16", ParamValue = utcNow },
            new NpOnDbCommandParam { ParamName = "p17", ParamValue = dto },
            new NpOnDbCommandParam { ParamName = "p18", ParamValue = dateOnly },
            new NpOnDbCommandParam { ParamName = "p19", ParamValue = timeOnly },
            new NpOnDbCommandParam { ParamName = "p20", ParamValue = duration },
            new NpOnDbCommandParam { ParamName = "p21", ParamValue = bytes },
            new NpOnDbCommandParam { ParamName = "p22", ParamValue = ESqliteTestStatus.Synced },
            new NpOnDbCommandParam { ParamName = "p23", ParamValue = null },
            new NpOnDbCommandParam { ParamName = "p24", ParamValue = DBNull.Value },
            new NpOnDbCommandParam { ParamName = "p25", ParamValue = payload }
        };

        var insertRes = await driver.Execute(new NpOnDbCommand(EDb.Sqlite, insertSql, parameters));
        Assert.True(insertRes.Status);

        var rows = await driver.QueryAsync<SqliteAllTypesRModel>(
            new NpOnDbCommand(EDb.Sqlite, "SELECT * FROM edge_all_types;"));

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
        Assert.Equal(999.95m, m.ColDecimal);
        Assert.True(m.ColBool);
        Assert.Equal("sqlite_edge_ok", m.ColString);
        Assert.Equal('Z', m.ColChar);
        Assert.Equal(guid, m.ColUuid);
        Assert.Equal(utcNow, m.ColDateTime.ToUniversalTime());
        Assert.Equal(dto, m.ColDateTimeOffset);
        Assert.Equal(dateOnly, m.ColDate);
        Assert.Equal(timeOnly, m.ColTime);
        Assert.Equal(duration, m.ColDuration);
        Assert.Equal(bytes, m.ColBytes);
        Assert.Equal(ESqliteTestStatus.Synced, m.ColEnum);
        Assert.Null(m.ColNullableInt);
        Assert.Null(m.ColNullableGuid);
        Assert.NotNull(m.ColJson);
        Assert.Equal("ECG-01", m.ColJson!.DeviceCode);
        Assert.Equal(92, m.ColJson.BatteryPct);
        Assert.Equal(["icu", "ble"], m.ColJson.Tags);
    }

    [Fact]
    public async Task Sqlite_WalTempFile_TransactionCommitAndRollback_ShouldWork()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"npon_wal_test_{Guid.NewGuid():N}.db");
        try
        {
            var opt = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetSynchronousMode(ESqliteSynchronousMode.Normal)
                .SetBusyTimeoutMs(5000);
            opt.SetConnectionString($"Data Source={dbPath};Pooling=False;");

            await using var driver = new SqliteDriver(opt);
            await driver.ConnectAsync(CancellationToken.None);

            // Verify WAL mode is active
            var modeRes = (SqliteResultSetWrapper)await driver.Execute(new NpOnDbCommand(EDb.Sqlite, "PRAGMA journal_mode;"));
            Assert.True(modeRes.Status);
            Assert.Equal("wal", modeRes.RowWrappers[0]!.GetRowWrapper()["journal_mode"].ValueAsObject?.ToString(), ignoreCase: true);

            // Create table & commit transaction
            var txRes = await driver.ExecuteWithTransaction([
                new NpOnDbCommand(EDb.Sqlite, "CREATE TABLE vitals (id INTEGER PRIMARY KEY, bpm INTEGER NOT NULL);"),
                new NpOnDbCommand(EDb.Sqlite, "INSERT INTO vitals (id, bpm) VALUES (1, 72);"),
                new NpOnDbCommand(EDb.Sqlite, "INSERT INTO vitals (id, bpm) VALUES (2, 78);")
            ]);
            Assert.All(txRes.Values, r => Assert.True(r.Status));

            // Failing transaction should roll back
            var rollbackRes = await driver.ExecuteWithTransaction([
                new NpOnDbCommand(EDb.Sqlite, "INSERT INTO vitals (id, bpm) VALUES (3, 85);"),
                new NpOnDbCommand(EDb.Sqlite, "INSERT INTO vitals (id, bpm) VALUES (1, 99);") // PK violation
            ]);
            Assert.Contains(rollbackRes.Values, r => !r.Status);

            var countRes = (SqliteResultSetWrapper)await driver.Execute(new NpOnDbCommand(EDb.Sqlite, "SELECT COUNT(*) AS cnt FROM vitals;"));
            Assert.Equal(2L, Convert.ToInt64(countRes.RowWrappers[0]!.GetRowWrapper()["cnt"].ValueAsObject));
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var f = dbPath + suffix;
                if (File.Exists(f)) File.Delete(f);
            }
        }
    }

    [Fact]
    public void Sqlite_DynamicILEmit_DelegateCaching_And_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.CreateVersion7();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_uuid"] = new("col_uuid", typeof(string), "TEXT", true),
            ["col_string"] = new("col_string", typeof(string), "TEXT", false),
            ["col_int32"] = new("col_int32", typeof(long), "INTEGER", false),
            ["col_bool"] = new("col_bool", typeof(long), "INTEGER", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_uuid"] = 0, ["col_string"] = 1, ["col_int32"] = 2, ["col_bool"] = 3
        };

        var mapper1 = SqliteMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var mapper2 = SqliteMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        Assert.Same(mapper1, mapper2);

        var rowWrapper = new SqliteRowWrapper(new object[] { guid.ToString("D"), "edge_bench", 777L, 1L }, mapper1);
        var table = new SqliteBenchmarkTableWrapper([rowWrapper]);

        for (int i = 0; i < 100; i++)
            _ = table.ToList<SqliteAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<SqliteAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColUuid != guid)
                throw new InvalidOperationException("SQLite benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] SQLite IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }

    private sealed class SqliteBenchmarkTableWrapper : NpOnWrapperResult, INpOnTableWrapper
    {
        private readonly Dictionary<int, INpOnRowWrapper?> _rows = new();
        public SqliteBenchmarkTableWrapper(IEnumerable<INpOnRowWrapper> rows)
        {
            int idx = 0;
            foreach (var r in rows) _rows[idx++] = r;
            SetSuccess();
        }
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rows;
        public INpOnCollectionWrapper CollectionWrappers => throw new NotImplementedException();
    }
}
