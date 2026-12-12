using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.MySqlExtCm.Results;
using MySqlConnector;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region MySQL Test Models

public enum EMySqlTestState : byte
{
    Draft = 0,
    Published = 1,
    Deleted = 2
}

public class MySqlConfigDto
{
    public string Region { get; set; } = string.Empty;
    public int MaxRetries { get; set; }
    public List<string> Endpoints { get; set; } = new();
}

public sealed record MySqlAllTypesRModel : NpOnBaseGrpcObject
{
    public sbyte ColTinyIntSigned { get; set; }
    public short ColSmallInt { get; set; }
    public int ColInt { get; set; }
    public long ColBigInt { get; set; }
    public byte ColTinyIntUnsigned { get; set; }
    public ushort ColSmallIntUnsigned { get; set; }
    public uint ColIntUnsigned { get; set; }
    public ulong ColBigIntUnsigned { get; set; }
    public float ColFloat { get; set; }
    public double ColDouble { get; set; }
    public decimal ColDecimal { get; set; }
    public bool ColBool { get; set; }
    public string? ColVarChar { get; set; }
    public char ColChar { get; set; }
    public Guid ColGuid { get; set; }
    public DateTime ColTimestamp { get; set; }
    public DateTimeOffset ColDateTimeOffset { get; set; }
    public DateOnly ColDate { get; set; }
    public TimeOnly ColTime { get; set; }
    public TimeSpan ColDuration { get; set; }
    public byte[]? ColBlob { get; set; }
    public EMySqlTestState ColState { get; set; }
    public int? ColNullableInt { get; set; }
    public Guid? ColNullableGuid { get; set; }
    public string[]? ColStringArray { get; set; }
    public MySqlConfigDto? ColJson { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public MySqlAllTypesRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(ColTinyIntSigned)] = "col_tinyint_signed";
        FieldMap[nameof(ColSmallInt)] = "col_smallint";
        FieldMap[nameof(ColInt)] = "col_int";
        FieldMap[nameof(ColBigInt)] = "col_bigint";
        FieldMap[nameof(ColTinyIntUnsigned)] = "col_tinyint_unsigned";
        FieldMap[nameof(ColSmallIntUnsigned)] = "col_smallint_unsigned";
        FieldMap[nameof(ColIntUnsigned)] = "col_int_unsigned";
        FieldMap[nameof(ColBigIntUnsigned)] = "col_bigint_unsigned";
        FieldMap[nameof(ColFloat)] = "col_float";
        FieldMap[nameof(ColDouble)] = "col_double";
        FieldMap[nameof(ColDecimal)] = "col_decimal";
        FieldMap[nameof(ColBool)] = "col_bool";
        FieldMap[nameof(ColVarChar)] = "col_varchar";
        FieldMap[nameof(ColChar)] = "col_char";
        FieldMap[nameof(ColGuid)] = "col_guid";
        FieldMap[nameof(ColTimestamp)] = "col_timestamp";
        FieldMap[nameof(ColDateTimeOffset)] = "col_datetimeoffset";
        FieldMap[nameof(ColDate)] = "col_date";
        FieldMap[nameof(ColTime)] = "col_time";
        FieldMap[nameof(ColDuration)] = "col_duration";
        FieldMap[nameof(ColBlob)] = "col_blob";
        FieldMap[nameof(ColState)] = "col_state";
        FieldMap[nameof(ColNullableInt)] = "col_nullable_int";
        FieldMap[nameof(ColNullableGuid)] = "col_nullable_guid";
        FieldMap[nameof(ColStringArray)] = "col_string_array";
        FieldMap[nameof(ColJson)] = "col_json";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
public class MySqlDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void MySqlUtils_NormalizeForMySqlConnector_ShouldCacheAndHandleAllTypes()
    {
        Assert.Equal((DBNull.Value, MySqlDbType.Null), MySqlUtils.NormalizeForMySqlConnector(null));
        Assert.Equal((DBNull.Value, MySqlDbType.Null), MySqlUtils.NormalizeForMySqlConnector(DBNull.Value));
        Assert.Null(MySqlUtils.NormalizeMySqlValue(DBNull.Value));

        // Signed / unsigned integers
        Assert.Equal(((sbyte)-12, MySqlDbType.Byte), MySqlUtils.NormalizeForMySqlConnector((sbyte)-12));
        Assert.Equal(((short)-300, MySqlDbType.Int16), MySqlUtils.NormalizeForMySqlConnector((short)-300));
        Assert.Equal((42, MySqlDbType.Int32), MySqlUtils.NormalizeForMySqlConnector(42));
        Assert.Equal((9999999999L, MySqlDbType.Int64), MySqlUtils.NormalizeForMySqlConnector(9999999999L));
        Assert.Equal(((byte)255, MySqlDbType.UByte), MySqlUtils.NormalizeForMySqlConnector((byte)255));
        Assert.Equal(((ushort)65000, MySqlDbType.UInt16), MySqlUtils.NormalizeForMySqlConnector((ushort)65000));
        Assert.Equal((4000000000u, MySqlDbType.UInt32), MySqlUtils.NormalizeForMySqlConnector(4000000000u));
        Assert.Equal((18000000000000000000ul, MySqlDbType.UInt64), MySqlUtils.NormalizeForMySqlConnector(18000000000000000000ul));

        // Float, double, decimal, bool, string, char, guid, blob
        Assert.Equal(MySqlDbType.Float, MySqlUtils.NormalizeForMySqlConnector(1.5f).DbType);
        Assert.Equal(MySqlDbType.Double, MySqlUtils.NormalizeForMySqlConnector(2.5d).DbType);
        Assert.Equal(MySqlDbType.Decimal, MySqlUtils.NormalizeForMySqlConnector(99.99m).DbType);
        Assert.Equal(MySqlDbType.Bool, MySqlUtils.NormalizeForMySqlConnector(true).DbType);
        Assert.Equal(MySqlDbType.VarChar, MySqlUtils.NormalizeForMySqlConnector("mysql").DbType);
        Assert.Equal(MySqlDbType.VarChar, MySqlUtils.NormalizeForMySqlConnector('X').DbType);
        Assert.Equal(MySqlDbType.Guid, MySqlUtils.NormalizeForMySqlConnector(Guid.NewGuid()).DbType);
        Assert.Equal(MySqlDbType.Blob, MySqlUtils.NormalizeForMySqlConnector(new byte[] { 1, 2, 3 }).DbType);

        // DateTime UTC / Local / Unspecified
        var unspec = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Unspecified);
        var (valUnspec, typeUnspec) = MySqlUtils.NormalizeForMySqlConnector(unspec);
        Assert.Equal(MySqlDbType.Timestamp, typeUnspec);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)valUnspec!).Kind);

        var local = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Local);
        var (valLocal, typeLocal) = MySqlUtils.NormalizeForMySqlConnector(local);
        Assert.Equal(MySqlDbType.Timestamp, typeLocal);
        Assert.Equal(local.ToUniversalTime(), valLocal);

        // DateTimeOffset, DateOnly, TimeOnly, TimeSpan
        var dto = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.FromHours(7));
        var (valDto, typeDto) = MySqlUtils.NormalizeForMySqlConnector(dto);
        Assert.Equal(MySqlDbType.DateTime, typeDto);
        Assert.Equal(dto.UtcDateTime, valDto);

        Assert.Equal(MySqlDbType.Date, MySqlUtils.NormalizeForMySqlConnector(new DateOnly(2026, 12, 6)).DbType);
        Assert.Equal(MySqlDbType.Time, MySqlUtils.NormalizeForMySqlConnector(new TimeOnly(11, 22, 33)).DbType);
        Assert.Equal(MySqlDbType.Time, MySqlUtils.NormalizeForMySqlConnector(TimeSpan.FromMinutes(45)).DbType);

        // Enum
        var (enumVal, enumType) = MySqlUtils.NormalizeForMySqlConnector(EMySqlTestState.Published);
        Assert.Equal((byte)1, enumVal);
        Assert.Equal(MySqlDbType.UByte, enumType);

        // Complex object -> JSON
        var cfg = new MySqlConfigDto { Region = "ap-southeast-1", MaxRetries = 3, Endpoints = ["db1", "db2"] };
        var (jsonVal, jsonType) = MySqlUtils.NormalizeForMySqlConnector(cfg);
        Assert.Equal(MySqlDbType.JSON, jsonType);
        Assert.Contains("\"Region\":\"ap-southeast-1\"", (string)jsonVal!);
    }

    [Fact]
    public void MySqlUtils_ConvertStringToMySqlConnectorType_ShouldSerializeJsonAndParseAllWidths()
    {
        Assert.Equal(DBNull.Value, MySqlUtils.ConvertStringToMySqlConnectorType(null, MySqlDbType.Int32));
        Assert.Equal(DBNull.Value, MySqlUtils.ConvertStringToMySqlConnectorType(DBNull.Value, MySqlDbType.JSON));

        // Regression test: complex object with MySqlDbType.JSON MUST serialize to JSON, not value.ToString()
        var cfg = new MySqlConfigDto { Region = "us-east-1", MaxRetries = 5, Endpoints = ["e1"] };
        var json = Assert.IsType<string>(MySqlUtils.ConvertStringToMySqlConnectorType(cfg, MySqlDbType.JSON));
        Assert.Contains("\"Region\":\"us-east-1\"", json);
        Assert.DoesNotContain("MySqlConfigDto", json);

        // Regression test: missing integer widths & Date/Time
        Assert.Equal((sbyte)-50, MySqlUtils.ConvertStringToMySqlConnectorType("-50", MySqlDbType.Byte));
        Assert.Equal((byte)200, MySqlUtils.ConvertStringToMySqlConnectorType("200", MySqlDbType.UByte));
        Assert.Equal((short)-1200, MySqlUtils.ConvertStringToMySqlConnectorType("-1200", MySqlDbType.Int16));
        Assert.Equal((ushort)55000, MySqlUtils.ConvertStringToMySqlConnectorType("55000", MySqlDbType.UInt16));
        Assert.Equal(123456, MySqlUtils.ConvertStringToMySqlConnectorType("123456", MySqlDbType.Int32));
        Assert.Equal(3500000000u, MySqlUtils.ConvertStringToMySqlConnectorType("3500000000", MySqlDbType.UInt32));
        Assert.Equal(9000000000L, MySqlUtils.ConvertStringToMySqlConnectorType("9000000000", MySqlDbType.Int64));
        Assert.Equal(17000000000000000000ul, MySqlUtils.ConvertStringToMySqlConnectorType("17000000000000000000", MySqlDbType.UInt64));

        Assert.Equal(new DateOnly(2026, 12, 6), MySqlUtils.ConvertStringToMySqlConnectorType("2026-12-06", MySqlDbType.Date));
        Assert.Equal(new TimeOnly(13, 45, 59), MySqlUtils.ConvertStringToMySqlConnectorType("13:45:59", MySqlDbType.Time));
        Assert.Equal(true, MySqlUtils.ConvertStringToMySqlConnectorType("true", MySqlDbType.Bool));
        Assert.Equal(12.34m, MySqlUtils.ConvertStringToMySqlConnectorType("12.34", MySqlDbType.Decimal));
        Assert.Equal((byte)2, MySqlUtils.ConvertStringToMySqlConnectorType(EMySqlTestState.Deleted, MySqlDbType.UByte));

        var g = Guid.NewGuid();
        Assert.Equal(g, MySqlUtils.ConvertStringToMySqlConnectorType(g.ToString(), MySqlDbType.Guid));
    }

    [Fact]
    public void MySqlCell_AndDynamicFactory_ShouldCacheDbTypeAndHandleNulls()
    {
        var guid = Guid.NewGuid();
        var cellGuid = MySqlCell<Guid>.FromMySqlConnector(guid, "char(36)", true);
        Assert.Equal(DbType.Guid, cellGuid.DbType);
        Assert.Equal(guid, cellGuid.Value);
        Assert.True(cellGuid.IsPrimaryKey);

        Assert.Equal(DbType.StringFixedLength, MySqlCell<char>.FromMySqlConnector('A', "char(1)", false).DbType);
        Assert.Equal(DbType.DateTimeOffset, MySqlCell<DateTimeOffset>.FromMySqlConnector(DateTimeOffset.UtcNow, "datetime", false).DbType);
        Assert.Equal(DbType.Date, MySqlCell<DateOnly>.FromMySqlConnector(new DateOnly(2026, 1, 1), "date", false).DbType);
        Assert.Equal(DbType.Time, MySqlCell<TimeOnly>.FromMySqlConnector(new TimeOnly(8, 0), "time", false).DbType);
        Assert.Equal(DbType.Time, MySqlCell<TimeSpan>.FromMySqlConnector(TimeSpan.FromHours(1), "time", false).DbType);
        Assert.Equal(DbType.Byte, MySqlCell<EMySqlTestState>.FromMySqlConnector((byte)1, "tinyint unsigned", false).DbType);

        var nullCell = MySqlCellDynamicFactory.Create(typeof(int?), DBNull.Value, "int", false);
        Assert.Equal(DbType.Int32, nullCell.DbType);
        Assert.Null(nullCell.ValueAsObject);
    }

    [Fact]
    public void MySqlMappingExtensions_RowAndColumnMapper_ShouldCacheDelegatesAndBeThreadSafe()
    {
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["id"] = new("id", typeof(Guid), "char(36)", true),
            ["name"] = new("name", typeof(string), "varchar", false),
            ["count"] = new("count", typeof(uint), "int unsigned", false)
        };
        var nameToIndexMap = new Dictionary<string, int> { ["id"] = 0, ["name"] = 1, ["count"] = 2 };

        var rowMapper1 = MySqlMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var rowMapper2 = MySqlMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        Assert.Same(rowMapper1, rowMapper2);

        var colMapper1 = MySqlMappingExtensions.CreateColumnMapper("count", schemaMap, nameToIndexMap);
        var colMapper2 = MySqlMappingExtensions.CreateColumnMapper("count", schemaMap, nameToIndexMap);
        Assert.Same(colMapper1, colMapper2);

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var rows = new List<object[]> { new object[] { id1, "first", 10u }, new object[] { id2, "second", 20u } };

        // RowWrapper ReInit
        var rw = new MySqlRowWrapper(rows[0], rowMapper1);
        Assert.Equal("first", rw.GetRowWrapper()["name"].ValueAsObject);
        rw.ReInit(rows[1], rowMapper1);
        Assert.Equal("second", rw.GetRowWrapper()["name"].ValueAsObject);

        // ColumnCollection
        var cols = new MySqlColumnCollection(rows, schemaMap, nameToIndexMap);
        Assert.Equal(3, cols.Count);
        Assert.Equal(20u, cols["count"].GetColumnWrapper()[1].ValueAsObject);

        // Concurrent thread safety
        var exceptions = new ConcurrentBag<Exception>();
        Parallel.For(0, 20, t =>
        {
            try
            {
                var mapper = MySqlMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
                for (int i = 0; i < 200; i++)
                {
                    var gid = Guid.NewGuid();
                    var c = mapper(new object[] { gid, $"my_{t}_{i}", (uint)i });
                    if (!gid.Equals(c["id"].ValueAsObject) || (uint)i != (uint)c["count"].ValueAsObject!)
                        throw new InvalidOperationException("Corrupted MySQL concurrent mapping");
                }
            }
            catch (Exception ex) { exceptions.Add(ex); }
        });
        Assert.Empty(exceptions);
    }

    [Fact]
    public void MySql_ToObject_ShouldMapAllDataTypesAndNulls()
    {
        var guid = Guid.NewGuid();
        var ts = new DateTime(2026, 12, 6, 11, 0, 0, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 11, 0, 0, TimeSpan.Zero);
        var dateOnly = new DateOnly(2026, 12, 6);
        var timeOnly = new TimeOnly(11, 30, 15);
        var duration = TimeSpan.FromMinutes(125);
        var blob = new byte[] { 7, 8, 9, 10 };
        var cfg = new MySqlConfigDto { Region = "eu-west-1", MaxRetries = 4, Endpoints = ["n1", "n2"] };

        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_tinyint_signed"] = new("col_tinyint_signed", typeof(sbyte), "tinyint", false),
            ["col_smallint"] = new("col_smallint", typeof(short), "smallint", false),
            ["col_int"] = new("col_int", typeof(int), "int", false),
            ["col_bigint"] = new("col_bigint", typeof(long), "bigint", false),
            ["col_tinyint_unsigned"] = new("col_tinyint_unsigned", typeof(byte), "tinyint unsigned", false),
            ["col_smallint_unsigned"] = new("col_smallint_unsigned", typeof(ushort), "smallint unsigned", false),
            ["col_int_unsigned"] = new("col_int_unsigned", typeof(uint), "int unsigned", false),
            ["col_bigint_unsigned"] = new("col_bigint_unsigned", typeof(ulong), "bigint unsigned", false),
            ["col_float"] = new("col_float", typeof(float), "float", false),
            ["col_double"] = new("col_double", typeof(double), "double", false),
            ["col_decimal"] = new("col_decimal", typeof(decimal), "decimal", false),
            ["col_bool"] = new("col_bool", typeof(bool), "tinyint(1)", false),
            ["col_varchar"] = new("col_varchar", typeof(string), "varchar", false),
            ["col_char"] = new("col_char", typeof(char), "char(1)", false),
            ["col_guid"] = new("col_guid", typeof(Guid), "char(36)", true),
            ["col_timestamp"] = new("col_timestamp", typeof(DateTime), "timestamp", false),
            ["col_datetimeoffset"] = new("col_datetimeoffset", typeof(DateTimeOffset), "datetime", false),
            ["col_date"] = new("col_date", typeof(DateOnly), "date", false),
            ["col_time"] = new("col_time", typeof(TimeOnly), "time", false),
            ["col_duration"] = new("col_duration", typeof(TimeSpan), "time", false),
            ["col_blob"] = new("col_blob", typeof(byte[]), "blob", false),
            ["col_state"] = new("col_state", typeof(byte), "tinyint unsigned", false),
            ["col_nullable_int"] = new("col_nullable_int", typeof(int?), "int", false),
            ["col_nullable_guid"] = new("col_nullable_guid", typeof(Guid?), "char(36)", false),
            ["col_string_array"] = new("col_string_array", typeof(string), "json", false),
            ["col_json"] = new("col_json", typeof(string), "json", false)
        };
        var nameToIndexMap = schemaMap.Keys.Select((k, idx) => (k, idx)).ToDictionary(x => x.k, x => x.idx);
        var mapper = MySqlMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);

        var rowValues = new object?[]
        {
            (sbyte)-15, (short)-2500, 77777, 8888888888L,
            (byte)210, (ushort)54321, 3100000000u, 16000000000000000000ul,
            4.5f, 6.283185, 321.45m, true, "mysql_ok", 'Y',
            guid, ts, dto, dateOnly, timeOnly, duration,
            blob, (byte)EMySqlTestState.Published, DBNull.Value, null,
            "[\"k1\",\"k2\"]", JsonSerializer.Serialize(cfg)
        };

        var rowWrapper = new MySqlRowWrapper(rowValues!, mapper);
        var table = new MockTableWrapper([rowWrapper]);
        var mapped = table.ToFirstOrDefault<MySqlAllTypesRModel>();

        Assert.NotNull(mapped);
        Assert.Equal((sbyte)-15, mapped!.ColTinyIntSigned);
        Assert.Equal((short)-2500, mapped.ColSmallInt);
        Assert.Equal(77777, mapped.ColInt);
        Assert.Equal(8888888888L, mapped.ColBigInt);
        Assert.Equal((byte)210, mapped.ColTinyIntUnsigned);
        Assert.Equal((ushort)54321, mapped.ColSmallIntUnsigned);
        Assert.Equal(3100000000u, mapped.ColIntUnsigned);
        Assert.Equal(16000000000000000000ul, mapped.ColBigIntUnsigned);
        Assert.Equal(4.5f, mapped.ColFloat);
        Assert.Equal(6.283185, mapped.ColDouble);
        Assert.Equal(321.45m, mapped.ColDecimal);
        Assert.True(mapped.ColBool);
        Assert.Equal("mysql_ok", mapped.ColVarChar);
        Assert.Equal('Y', mapped.ColChar);
        Assert.Equal(guid, mapped.ColGuid);
        Assert.Equal(ts, mapped.ColTimestamp);
        Assert.Equal(dto, mapped.ColDateTimeOffset);
        Assert.Equal(dateOnly, mapped.ColDate);
        Assert.Equal(timeOnly, mapped.ColTime);
        Assert.Equal(duration, mapped.ColDuration);
        Assert.Equal(blob, mapped.ColBlob);
        Assert.Equal(EMySqlTestState.Published, mapped.ColState);
        Assert.Null(mapped.ColNullableInt);
        Assert.Null(mapped.ColNullableGuid);
        Assert.Equal(["k1", "k2"], mapped.ColStringArray!);
        Assert.NotNull(mapped.ColJson);
        Assert.Equal("eu-west-1", mapped.ColJson!.Region);
        Assert.Equal(4, mapped.ColJson.MaxRetries);
    }

    [Fact]
    public void MySql_DynamicILEmit_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.NewGuid();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_guid"] = new("col_guid", typeof(Guid), "char(36)", true),
            ["col_varchar"] = new("col_varchar", typeof(string), "varchar", false),
            ["col_int"] = new("col_int", typeof(int), "int", false),
            ["col_bool"] = new("col_bool", typeof(bool), "tinyint(1)", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_guid"] = 0, ["col_varchar"] = 1, ["col_int"] = 2, ["col_bool"] = 3
        };

        var mapper = MySqlMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var rowWrapper = new MySqlRowWrapper(new object[] { guid, "bench", 999, true }, mapper);
        var table = new MockTableWrapper([rowWrapper]);

        for (int i = 0; i < 100; i++)
            _ = table.ToList<MySqlAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<MySqlAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColGuid != guid)
                throw new InvalidOperationException("MySQL benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] MySQL IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }
}
