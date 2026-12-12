using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Results;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region ClickHouse Test Models

public enum EClickHouseTestStatus : byte
{
    Inactive = 0,
    Active = 1,
    Archived = 2
}

public class ClickHousePayloadDto
{
    public string Code { get; set; } = string.Empty;
    public int Priority { get; set; }
    public List<string> Labels { get; set; } = new();
}

public sealed record ClickHouseAllTypesRModel : NpOnBaseGrpcObject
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
    public EClickHouseTestStatus ColEnum { get; set; }
    public int? ColNullableInt { get; set; }
    public Guid? ColNullableGuid { get; set; }
    public string[]? ColStringArray { get; set; }
    public List<int>? ColIntList { get; set; }
    public ClickHousePayloadDto? ColJson { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public ClickHouseAllTypesRModel()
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
        FieldMap[nameof(ColStringArray)] = "col_string_array";
        FieldMap[nameof(ColIntList)] = "col_int_list";
        FieldMap[nameof(ColJson)] = "col_json";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
public class ClickHouseDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void ClickHouseUtils_GetDbType_ShouldSupportAllDotNetDataTypes()
    {
        Assert.Equal(DbType.SByte, ClickHouseUtils.GetDbType(typeof(sbyte)));
        Assert.Equal(DbType.Int16, ClickHouseUtils.GetDbType(typeof(short)));
        Assert.Equal(DbType.Int32, ClickHouseUtils.GetDbType(typeof(int)));
        Assert.Equal(DbType.Int64, ClickHouseUtils.GetDbType(typeof(long)));
        Assert.Equal(DbType.Byte, ClickHouseUtils.GetDbType(typeof(byte)));
        Assert.Equal(DbType.UInt16, ClickHouseUtils.GetDbType(typeof(ushort)));
        Assert.Equal(DbType.UInt32, ClickHouseUtils.GetDbType(typeof(uint)));
        Assert.Equal(DbType.UInt64, ClickHouseUtils.GetDbType(typeof(ulong)));
        Assert.Equal(DbType.Single, ClickHouseUtils.GetDbType(typeof(float)));
        Assert.Equal(DbType.Double, ClickHouseUtils.GetDbType(typeof(double)));
        Assert.Equal(DbType.Decimal, ClickHouseUtils.GetDbType(typeof(decimal)));
        Assert.Equal(DbType.Boolean, ClickHouseUtils.GetDbType(typeof(bool)));
        Assert.Equal(DbType.String, ClickHouseUtils.GetDbType(typeof(string)));
        Assert.Equal(DbType.StringFixedLength, ClickHouseUtils.GetDbType(typeof(char)));
        Assert.Equal(DbType.Guid, ClickHouseUtils.GetDbType(typeof(Guid)));
        Assert.Equal(DbType.DateTime, ClickHouseUtils.GetDbType(typeof(DateTime)));
        Assert.Equal(DbType.DateTimeOffset, ClickHouseUtils.GetDbType(typeof(DateTimeOffset)));
        Assert.Equal(DbType.Date, ClickHouseUtils.GetDbType(typeof(DateOnly)));
        Assert.Equal(DbType.Time, ClickHouseUtils.GetDbType(typeof(TimeOnly)));
        Assert.Equal(DbType.Time, ClickHouseUtils.GetDbType(typeof(TimeSpan)));
        Assert.Equal(DbType.Binary, ClickHouseUtils.GetDbType(typeof(byte[])));

        // Nullable & Enum
        Assert.Equal(DbType.Int32, ClickHouseUtils.GetDbType(typeof(int?)));
        Assert.Equal(DbType.Guid, ClickHouseUtils.GetDbType(typeof(Guid?)));
        Assert.Equal(DbType.Byte, ClickHouseUtils.GetDbType(typeof(EClickHouseTestStatus)));
        Assert.Equal(DbType.Int32, ClickHouseUtils.GetDbType(typeof(ETestRole)));
        Assert.Equal(DbType.Object, ClickHouseUtils.GetDbType(typeof(ClickHousePayloadDto)));
    }

    [Fact]
    public void ClickHouseUtils_ConvertToClickHouseType_ShouldMapExactWidthsAndComplexTypes()
    {
        // Exact integer widths (regression test for Int8/Int16/UInt8/UInt16 bug)
        Assert.IsType<sbyte>(ClickHouseUtils.ConvertToClickHouseType("-42", EClickHouseDbType.Int8));
        Assert.Equal((sbyte)-42, ClickHouseUtils.ConvertToClickHouseType("-42", EClickHouseDbType.Int8));

        Assert.IsType<short>(ClickHouseUtils.ConvertToClickHouseType("-12345", EClickHouseDbType.Int16));
        Assert.Equal((short)-12345, ClickHouseUtils.ConvertToClickHouseType("-12345", EClickHouseDbType.Int16));

        Assert.IsType<int>(ClickHouseUtils.ConvertToClickHouseType("987654", EClickHouseDbType.Int32));
        Assert.Equal(987654, ClickHouseUtils.ConvertToClickHouseType("987654", EClickHouseDbType.Int32));

        Assert.IsType<long>(ClickHouseUtils.ConvertToClickHouseType("9876543210123", EClickHouseDbType.Int64));

        Assert.IsType<byte>(ClickHouseUtils.ConvertToClickHouseType("250", EClickHouseDbType.UInt8));
        Assert.Equal((byte)250, ClickHouseUtils.ConvertToClickHouseType("250", EClickHouseDbType.UInt8));

        Assert.IsType<ushort>(ClickHouseUtils.ConvertToClickHouseType("65000", EClickHouseDbType.UInt16));
        Assert.Equal((ushort)65000, ClickHouseUtils.ConvertToClickHouseType("65000", EClickHouseDbType.UInt16));

        Assert.IsType<uint>(ClickHouseUtils.ConvertToClickHouseType("4000000000", EClickHouseDbType.UInt32));
        Assert.IsType<ulong>(ClickHouseUtils.ConvertToClickHouseType("18000000000000000000", EClickHouseDbType.UInt64));

        // Floating, decimal, bool, guid
        Assert.Equal(3.5f, ClickHouseUtils.ConvertToClickHouseType("3.5", EClickHouseDbType.Float32));
        Assert.Equal(3.14159, ClickHouseUtils.ConvertToClickHouseType("3.14159", EClickHouseDbType.Float64));
        Assert.Equal(12345.67m, ClickHouseUtils.ConvertToClickHouseType("12345.67", EClickHouseDbType.Decimal));
        Assert.Equal(true, ClickHouseUtils.ConvertToClickHouseType("true", EClickHouseDbType.Bool));

        var g = Guid.NewGuid();
        Assert.Equal(g, ClickHouseUtils.ConvertToClickHouseType(g.ToString(), EClickHouseDbType.UUID));

        // Temporal: Date/Date32, DateTime UTC/Local/Unspecified, DateTimeOffset
        Assert.Equal(new DateOnly(2026, 12, 6), ClickHouseUtils.ConvertToClickHouseType("2026-12-06", EClickHouseDbType.Date32));

        var unspecDt = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Unspecified);
        var normUnspec = Assert.IsType<DateTime>(ClickHouseUtils.ConvertToClickHouseType(unspecDt, EClickHouseDbType.DateTime64));
        Assert.Equal(DateTimeKind.Utc, normUnspec.Kind);

        var localDt = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Local);
        var normLocal = Assert.IsType<DateTime>(ClickHouseUtils.ConvertToClickHouseType(localDt, EClickHouseDbType.DateTime64));
        Assert.Equal(DateTimeKind.Utc, normLocal.Kind);
        Assert.Equal(localDt.ToUniversalTime(), normLocal);

        var dto = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.FromHours(7));
        Assert.Equal(dto.UtcDateTime, ClickHouseUtils.ConvertToClickHouseType(dto, EClickHouseDbType.DateTime64));

        // Enum & Complex object -> JSON
        Assert.Equal((byte)1, ClickHouseUtils.ConvertToClickHouseType(EClickHouseTestStatus.Active, EClickHouseDbType.UInt8));
        var payload = new ClickHousePayloadDto { Code = "CH-01", Priority = 9, Labels = ["fast", "olap"] };
        var json = Assert.IsType<string>(ClickHouseUtils.ConvertToClickHouseType(payload, EClickHouseDbType.Object));
        Assert.Contains("\"Code\":\"CH-01\"", json);

        // Null / DBNull safety
        Assert.Equal(DBNull.Value, ClickHouseUtils.ConvertToClickHouseType(null, EClickHouseDbType.Int32));
        Assert.Equal(DBNull.Value, ClickHouseUtils.ConvertToClickHouseType(DBNull.Value, EClickHouseDbType.String));
        Assert.Null(ClickHouseUtils.NormalizeClickHouseValue(DBNull.Value));
    }

    [Fact]
    public void ClickHouseUtils_NormalizeForClickHouse_ShouldInferTypesCorrectly()
    {
        Assert.Equal((DBNull.Value, EClickHouseDbType.Unknown), ClickHouseUtils.NormalizeForClickHouse(null));
        Assert.Equal(EClickHouseDbType.Int8, ClickHouseUtils.NormalizeForClickHouse((sbyte)-1).DbType);
        Assert.Equal(EClickHouseDbType.UInt16, ClickHouseUtils.NormalizeForClickHouse((ushort)500).DbType);
        Assert.Equal(EClickHouseDbType.UUID, ClickHouseUtils.NormalizeForClickHouse(Guid.NewGuid()).DbType);
        Assert.Equal(EClickHouseDbType.Date32, ClickHouseUtils.NormalizeForClickHouse(new DateOnly(2026, 12, 6)).DbType);
        Assert.Equal(EClickHouseDbType.Array, ClickHouseUtils.NormalizeForClickHouse(new[] { "a", "b" }).DbType);

        var (enumVal, enumType) = ClickHouseUtils.NormalizeForClickHouse(EClickHouseTestStatus.Archived);
        Assert.Equal((byte)2, enumVal);
        Assert.Equal(EClickHouseDbType.UInt8, enumType);

        var (jsonVal, jsonType) = ClickHouseUtils.NormalizeForClickHouse(new ClickHousePayloadDto { Code = "X", Priority = 3 });
        Assert.Equal(EClickHouseDbType.Object, jsonType);
        Assert.Contains("\"Code\":\"X\"", (string)jsonVal!);
    }

    [Fact]
    public void ClickHouseCell_AndDynamicFactory_ShouldCacheDbTypeAndHandleNulls()
    {
        var guid = Guid.NewGuid();
        var cellGuid = ClickHouseCell<Guid>.FromClickHouse(guid, "UUID", true);
        Assert.Equal(DbType.Guid, cellGuid.DbType);
        Assert.Equal(guid, cellGuid.Value);
        Assert.True(cellGuid.IsPrimaryKey);

        var cellNull = ClickHouseCellDynamicFactory.Create(typeof(int?), DBNull.Value, "Nullable(Int32)", false);
        Assert.Equal(DbType.Int32, cellNull.DbType);
        Assert.Null(cellNull.ValueAsObject);

        var cellDateOnly = ClickHouseCellDynamicFactory.Create(typeof(DateOnly), new DateOnly(2026, 5, 1), "Date32", false);
        Assert.Equal(DbType.Date, cellDateOnly.DbType);
        Assert.Equal(new DateOnly(2026, 5, 1), cellDateOnly.ValueAsObject);
    }

    [Fact]
    public void ClickHouseMappingExtensions_RowAndColumnMapper_ShouldCacheDelegatesAndBeThreadSafe()
    {
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["id"] = new("id", typeof(Guid), "UUID", true),
            ["name"] = new("name", typeof(string), "String", false),
            ["score"] = new("score", typeof(long), "Int64", false)
        };
        var nameToIndexMap = new Dictionary<string, int> { ["id"] = 0, ["name"] = 1, ["score"] = 2 };

        var rowMapper1 = ClickHouseMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var rowMapper2 = ClickHouseMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        Assert.Same(rowMapper1, rowMapper2);

        var colMapper1 = ClickHouseMappingExtensions.CreateColumnMapper("score", schemaMap, nameToIndexMap);
        var colMapper2 = ClickHouseMappingExtensions.CreateColumnMapper("score", schemaMap, nameToIndexMap);
        Assert.Same(colMapper1, colMapper2);

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var rows = new List<object[]> { new object[] { id1, "alpha", 100L }, new object[] { id2, "beta", 200L } };

        // RowWrapper ReInit test
        var rowWrapper = new ClickHouseRowWrapper(rows[0], rowMapper1);
        Assert.Equal("alpha", rowWrapper.GetRowWrapper()["name"].ValueAsObject);
        rowWrapper.ReInit(rows[1], rowMapper1);
        Assert.Equal("beta", rowWrapper.GetRowWrapper()["name"].ValueAsObject);

        // ColumnCollection test
        var colCollection = new ClickHouseColumnCollection(rows, schemaMap, nameToIndexMap);
        Assert.Equal(3, colCollection.Count);
        Assert.Equal(200L, colCollection["score"].GetColumnWrapper()[1].ValueAsObject);
        Assert.Equal(id1, colCollection[0].GetColumnWrapper()[0].ValueAsObject);

        // Multi-threaded stress test
        var exceptions = new ConcurrentBag<Exception>();
        Parallel.For(0, 20, t =>
        {
            try
            {
                var mapper = ClickHouseMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
                for (int i = 0; i < 200; i++)
                {
                    var gid = Guid.NewGuid();
                    var cells = mapper(new object[] { gid, $"u_{t}_{i}", (long)i });
                    if (!gid.Equals(cells["id"].ValueAsObject) || (long)i != (long)cells["score"].ValueAsObject!)
                        throw new InvalidOperationException("Corrupted ClickHouse concurrent mapping");
                }
            }
            catch (Exception ex) { exceptions.Add(ex); }
        });
        Assert.Empty(exceptions);
    }

    [Fact]
    public void ClickHouse_ToObject_ShouldMapAllDataTypesAndNulls()
    {
        var guid = Guid.NewGuid();
        var utcNow = new DateTime(2026, 12, 6, 8, 30, 0, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 8, 30, 0, TimeSpan.Zero);
        var dateOnly = new DateOnly(2026, 12, 6);
        var timeOnly = new TimeOnly(14, 45, 30);
        var duration = TimeSpan.FromMinutes(95);
        var bytes = new byte[] { 1, 2, 3, 255 };
        var payload = new ClickHousePayloadDto { Code = "CH-99", Priority = 5, Labels = ["a", "b"] };

        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_int8"] = new("col_int8", typeof(sbyte), "Int8", false),
            ["col_int16"] = new("col_int16", typeof(short), "Int16", false),
            ["col_int32"] = new("col_int32", typeof(int), "Int32", false),
            ["col_int64"] = new("col_int64", typeof(long), "Int64", false),
            ["col_uint8"] = new("col_uint8", typeof(byte), "UInt8", false),
            ["col_uint16"] = new("col_uint16", typeof(ushort), "UInt16", false),
            ["col_uint32"] = new("col_uint32", typeof(uint), "UInt32", false),
            ["col_uint64"] = new("col_uint64", typeof(ulong), "UInt64", false),
            ["col_float32"] = new("col_float32", typeof(float), "Float32", false),
            ["col_float64"] = new("col_float64", typeof(double), "Float64", false),
            ["col_decimal"] = new("col_decimal", typeof(decimal), "Decimal(18,4)", false),
            ["col_bool"] = new("col_bool", typeof(bool), "Bool", false),
            ["col_string"] = new("col_string", typeof(string), "String", false),
            ["col_char"] = new("col_char", typeof(char), "FixedString(1)", false),
            ["col_uuid"] = new("col_uuid", typeof(Guid), "UUID", true),
            ["col_datetime"] = new("col_datetime", typeof(DateTime), "DateTime64(3)", false),
            ["col_datetime_offset"] = new("col_datetime_offset", typeof(DateTimeOffset), "DateTime64(3)", false),
            ["col_date"] = new("col_date", typeof(DateOnly), "Date32", false),
            ["col_time"] = new("col_time", typeof(TimeOnly), "String", false),
            ["col_duration"] = new("col_duration", typeof(TimeSpan), "Int64", false),
            ["col_bytes"] = new("col_bytes", typeof(byte[]), "String", false),
            ["col_enum"] = new("col_enum", typeof(byte), "UInt8", false),
            ["col_nullable_int"] = new("col_nullable_int", typeof(int?), "Nullable(Int32)", false),
            ["col_nullable_guid"] = new("col_nullable_guid", typeof(Guid?), "Nullable(UUID)", false),
            ["col_string_array"] = new("col_string_array", typeof(string[]), "Array(String)", false),
            ["col_int_list"] = new("col_int_list", typeof(int[]), "Array(Int32)", false),
            ["col_json"] = new("col_json", typeof(string), "Object('json')", false)
        };
        var nameToIndexMap = schemaMap.Keys.Select((k, idx) => (k, idx)).ToDictionary(x => x.k, x => x.idx);
        var mapper = ClickHouseMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);

        var rowValues = new object?[]
        {
            (sbyte)-12, (short)-3200, 42000, 9000000000L,
            (byte)200, (ushort)50000, 3000000000u, 15000000000000000000ul,
            1.5f, 2.718281828, 999.95m, true, "clickhouse_ok", 'Z',
            guid, utcNow, dto, dateOnly, timeOnly, duration,
            bytes, (byte)EClickHouseTestStatus.Active, DBNull.Value, null,
            new[] { "x", "y" }, new[] { 10, 20, 30 }, JsonSerializer.Serialize(payload)
        };

        var rowWrapper = new ClickHouseRowWrapper(rowValues!, mapper);
        var table = new MockTableWrapper([rowWrapper]);
        var mapped = table.ToFirstOrDefault<ClickHouseAllTypesRModel>();

        Assert.NotNull(mapped);
        Assert.Equal((sbyte)-12, mapped!.ColInt8);
        Assert.Equal((short)-3200, mapped.ColInt16);
        Assert.Equal(42000, mapped.ColInt32);
        Assert.Equal(9000000000L, mapped.ColInt64);
        Assert.Equal((byte)200, mapped.ColUInt8);
        Assert.Equal((ushort)50000, mapped.ColUInt16);
        Assert.Equal(3000000000u, mapped.ColUInt32);
        Assert.Equal(15000000000000000000ul, mapped.ColUInt64);
        Assert.Equal(1.5f, mapped.ColFloat32);
        Assert.Equal(2.718281828, mapped.ColFloat64);
        Assert.Equal(999.95m, mapped.ColDecimal);
        Assert.True(mapped.ColBool);
        Assert.Equal("clickhouse_ok", mapped.ColString);
        Assert.Equal('Z', mapped.ColChar);
        Assert.Equal(guid, mapped.ColUuid);
        Assert.Equal(utcNow, mapped.ColDateTime);
        Assert.Equal(dto, mapped.ColDateTimeOffset);
        Assert.Equal(dateOnly, mapped.ColDate);
        Assert.Equal(timeOnly, mapped.ColTime);
        Assert.Equal(duration, mapped.ColDuration);
        Assert.Equal(bytes, mapped.ColBytes);
        Assert.Equal(EClickHouseTestStatus.Active, mapped.ColEnum);
        Assert.Null(mapped.ColNullableInt);
        Assert.Null(mapped.ColNullableGuid);
        Assert.Equal(["x", "y"], mapped.ColStringArray!);
        Assert.Equal([10, 20, 30], mapped.ColIntList);
        Assert.NotNull(mapped.ColJson);
        Assert.Equal("CH-99", mapped.ColJson!.Code);
        Assert.Equal(5, mapped.ColJson.Priority);
    }

    [Fact]
    public void ClickHouse_DynamicILEmit_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.NewGuid();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_uuid"] = new("col_uuid", typeof(Guid), "UUID", true),
            ["col_string"] = new("col_string", typeof(string), "String", false),
            ["col_int32"] = new("col_int32", typeof(int), "Int32", false),
            ["col_bool"] = new("col_bool", typeof(bool), "Bool", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_uuid"] = 0, ["col_string"] = 1, ["col_int32"] = 2, ["col_bool"] = 3
        };

        var mapper = ClickHouseMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var rowWrapper = new ClickHouseRowWrapper(new object[] { guid, "bench", 777, true }, mapper);
        var table = new MockTableWrapper([rowWrapper]);

        // Warmup IL Emit caches
        for (int i = 0; i < 100; i++)
            _ = table.ToList<ClickHouseAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<ClickHouseAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColUuid != guid)
                throw new InvalidOperationException("ClickHouse benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] ClickHouse IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }
}
