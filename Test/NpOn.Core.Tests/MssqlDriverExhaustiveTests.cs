using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.MssqlExtCm.Results;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region MSSQL Test Models

public enum EMssqlTestTier : short
{
    Free = 0,
    Pro = 10,
    Enterprise = 20
}

public class MssqlMetadataDto
{
    public string Tenant { get; set; } = string.Empty;
    public int Quota { get; set; }
    public List<string> Features { get; set; } = new();
}

public sealed record MssqlAllTypesRModel : NpOnBaseGrpcObject
{
    public sbyte ColSByte { get; set; }
    public short ColSmallInt { get; set; }
    public int ColInt { get; set; }
    public long ColBigInt { get; set; }
    public byte ColTinyInt { get; set; }
    public ushort ColUShort { get; set; }
    public uint ColUInt { get; set; }
    public ulong ColULong { get; set; }
    public float ColReal { get; set; }
    public double ColFloat { get; set; }
    public decimal ColDecimal { get; set; }
    public bool ColBit { get; set; }
    public string? ColNVarChar { get; set; }
    public char ColNChar { get; set; }
    public Guid ColUniqueIdentifier { get; set; }
    public DateTime ColDateTime2 { get; set; }
    public DateTimeOffset ColDateTimeOffset { get; set; }
    public DateOnly ColDate { get; set; }
    public TimeOnly ColTime { get; set; }
    public TimeSpan ColDuration { get; set; }
    public byte[]? ColVarBinary { get; set; }
    public EMssqlTestTier ColTier { get; set; }
    public int? ColNullableInt { get; set; }
    public Guid? ColNullableGuid { get; set; }
    public string[]? ColTags { get; set; }
    public MssqlMetadataDto? ColJson { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public MssqlAllTypesRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(ColSByte)] = "col_sbyte";
        FieldMap[nameof(ColSmallInt)] = "col_smallint";
        FieldMap[nameof(ColInt)] = "col_int";
        FieldMap[nameof(ColBigInt)] = "col_bigint";
        FieldMap[nameof(ColTinyInt)] = "col_tinyint";
        FieldMap[nameof(ColUShort)] = "col_ushort";
        FieldMap[nameof(ColUInt)] = "col_uint";
        FieldMap[nameof(ColULong)] = "col_ulong";
        FieldMap[nameof(ColReal)] = "col_real";
        FieldMap[nameof(ColFloat)] = "col_float";
        FieldMap[nameof(ColDecimal)] = "col_decimal";
        FieldMap[nameof(ColBit)] = "col_bit";
        FieldMap[nameof(ColNVarChar)] = "col_nvarchar";
        FieldMap[nameof(ColNChar)] = "col_nchar";
        FieldMap[nameof(ColUniqueIdentifier)] = "col_uid";
        FieldMap[nameof(ColDateTime2)] = "col_datetime2";
        FieldMap[nameof(ColDateTimeOffset)] = "col_datetimeoffset";
        FieldMap[nameof(ColDate)] = "col_date";
        FieldMap[nameof(ColTime)] = "col_time";
        FieldMap[nameof(ColDuration)] = "col_duration";
        FieldMap[nameof(ColVarBinary)] = "col_varbinary";
        FieldMap[nameof(ColTier)] = "col_tier";
        FieldMap[nameof(ColNullableInt)] = "col_nullable_int";
        FieldMap[nameof(ColNullableGuid)] = "col_nullable_guid";
        FieldMap[nameof(ColTags)] = "col_tags";
        FieldMap[nameof(ColJson)] = "col_json";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
public class MssqlDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void MssqlUtils_NormalizeForMssql_ShouldHandleAllTypesWithoutThrowing()
    {
        // Null & DBNull
        Assert.Equal((DBNull.Value, SqlDbType.Variant), MssqlUtils.NormalizeForMssql(null));
        Assert.Equal((DBNull.Value, SqlDbType.Variant), MssqlUtils.NormalizeForMssql(DBNull.Value));

        // Signed / unsigned integers
        Assert.Equal(((short)-5, SqlDbType.SmallInt), MssqlUtils.NormalizeForMssql((sbyte)-5));
        Assert.Equal(((short)-100, SqlDbType.SmallInt), MssqlUtils.NormalizeForMssql((short)-100));
        Assert.Equal((42, SqlDbType.Int), MssqlUtils.NormalizeForMssql(42));
        Assert.Equal((1000L, SqlDbType.BigInt), MssqlUtils.NormalizeForMssql(1000L));
        Assert.Equal(((byte)255, SqlDbType.TinyInt), MssqlUtils.NormalizeForMssql((byte)255));
        Assert.Equal((60000, SqlDbType.Int), MssqlUtils.NormalizeForMssql((ushort)60000));
        Assert.Equal((3000000000L, SqlDbType.BigInt), MssqlUtils.NormalizeForMssql(3000000000u));
        Assert.Equal((18000000000000000000m, SqlDbType.Decimal), MssqlUtils.NormalizeForMssql(18000000000000000000ul));

        // Float, double, decimal, bool, string, char, guid, byte[]
        Assert.Equal(SqlDbType.Real, MssqlUtils.NormalizeForMssql(1.25f).SqlType);
        Assert.Equal(SqlDbType.Float, MssqlUtils.NormalizeForMssql(2.5d).SqlType);
        Assert.Equal(SqlDbType.Decimal, MssqlUtils.NormalizeForMssql(99.95m).SqlType);
        Assert.Equal(SqlDbType.Bit, MssqlUtils.NormalizeForMssql(true).SqlType);
        Assert.Equal(SqlDbType.NVarChar, MssqlUtils.NormalizeForMssql("hello").SqlType);
        Assert.Equal(SqlDbType.NChar, MssqlUtils.NormalizeForMssql('A').SqlType);
        Assert.Equal(SqlDbType.UniqueIdentifier, MssqlUtils.NormalizeForMssql(Guid.NewGuid()).SqlType);
        Assert.Equal(SqlDbType.VarBinary, MssqlUtils.NormalizeForMssql(new byte[] { 1, 2 }).SqlType);

        // Temporal
        Assert.Equal(SqlDbType.DateTime2, MssqlUtils.NormalizeForMssql(DateTime.UtcNow).SqlType);
        Assert.Equal(SqlDbType.DateTimeOffset, MssqlUtils.NormalizeForMssql(DateTimeOffset.UtcNow).SqlType);
        Assert.Equal(SqlDbType.Date, MssqlUtils.NormalizeForMssql(new DateOnly(2026, 12, 6)).SqlType);
        Assert.Equal(SqlDbType.Time, MssqlUtils.NormalizeForMssql(new TimeOnly(12, 30, 0)).SqlType);
        Assert.Equal(SqlDbType.Time, MssqlUtils.NormalizeForMssql(TimeSpan.FromMinutes(15)).SqlType);

        // Enum (previously threw ArgumentException via SqlParameter)
        var (enumVal, enumType) = MssqlUtils.NormalizeForMssql(EMssqlTestTier.Enterprise);
        Assert.Equal((short)20, enumVal);
        Assert.Equal(SqlDbType.SmallInt, enumType);

        // Complex Object -> JSON in NVarChar (previously threw ArgumentException)
        var meta = new MssqlMetadataDto { Tenant = "acme", Quota = 500, Features = ["sso", "audit"] };
        var (jsonVal, jsonType) = MssqlUtils.NormalizeForMssql(meta);
        Assert.Equal(SqlDbType.NVarChar, jsonType);
        Assert.Contains("\"Tenant\":\"acme\"", (string)jsonVal!);

        // Array/List -> JSON in NVarChar
        var (arrVal, arrType) = MssqlUtils.NormalizeForMssql(new[] { "a", "b" });
        Assert.Equal(SqlDbType.NVarChar, arrType);
        Assert.Equal("[\"a\",\"b\"]", (string)arrVal!);
    }

    [Fact]
    public void MssqlUtils_ConvertStringToMssqlType_ShouldConvertAllSupportedTypes()
    {
        Assert.Equal(DBNull.Value, MssqlUtils.ConvertStringToMssqlType(null, SqlDbType.Int));
        Assert.Equal(DBNull.Value, MssqlUtils.ConvertStringToMssqlType(DBNull.Value, SqlDbType.NVarChar));
        Assert.Null(MssqlUtils.NormalizeMssqlValue(DBNull.Value));

        // Int16 / Date / Time / Binary (previously missing)
        Assert.Equal((short)321, MssqlUtils.ConvertStringToMssqlType("321", SqlDbType.SmallInt));
        Assert.Equal(new DateOnly(2026, 12, 6), MssqlUtils.ConvertStringToMssqlType("2026-12-06", SqlDbType.Date));
        Assert.Equal(new TimeOnly(16, 20, 10), MssqlUtils.ConvertStringToMssqlType("16:20:10", SqlDbType.Time));

        var rawBytes = new byte[] { 10, 20, 30, 40 };
        var decoded = Assert.IsType<byte[]>(MssqlUtils.ConvertStringToMssqlType(Convert.ToBase64String(rawBytes), SqlDbType.VarBinary));
        Assert.Equal(rawBytes, decoded);

        // Standard numeric, bool, guid, enum, complex JSON
        Assert.Equal(12345, MssqlUtils.ConvertStringToMssqlType("12345", SqlDbType.Int));
        Assert.Equal(9876543210L, MssqlUtils.ConvertStringToMssqlType("9876543210", SqlDbType.BigInt));
        Assert.Equal(true, MssqlUtils.ConvertStringToMssqlType("true", SqlDbType.Bit));
        Assert.Equal(19.99m, MssqlUtils.ConvertStringToMssqlType("19.99", SqlDbType.Decimal));
        var guid = Guid.NewGuid();
        Assert.Equal(guid, MssqlUtils.ConvertStringToMssqlType(guid.ToString(), SqlDbType.UniqueIdentifier));
        Assert.Equal((short)10, MssqlUtils.ConvertStringToMssqlType(EMssqlTestTier.Pro, SqlDbType.SmallInt));

        var dto = new MssqlMetadataDto { Tenant = "t1", Quota = 10 };
        var json = Assert.IsType<string>(MssqlUtils.ConvertStringToMssqlType(dto, SqlDbType.NVarChar));
        Assert.Contains("\"Tenant\":\"t1\"", json);
    }

    [Fact]
    public void MssqlCell_ResolveDbType_AndDynamicFactory_ShouldCoverAllTypes()
    {
        Assert.Equal(DbType.SByte, MssqlCell<sbyte>.CachedDbType);
        Assert.Equal(DbType.Int16, MssqlCell<short>.CachedDbType);
        Assert.Equal(DbType.Int32, MssqlCell<int>.CachedDbType);
        Assert.Equal(DbType.Int64, MssqlCell<long>.CachedDbType);
        Assert.Equal(DbType.Byte, MssqlCell<byte>.CachedDbType);
        Assert.Equal(DbType.UInt16, MssqlCell<ushort>.CachedDbType);
        Assert.Equal(DbType.UInt32, MssqlCell<uint>.CachedDbType);
        Assert.Equal(DbType.UInt64, MssqlCell<ulong>.CachedDbType);
        Assert.Equal(DbType.Single, MssqlCell<float>.CachedDbType);
        Assert.Equal(DbType.Double, MssqlCell<double>.CachedDbType);
        Assert.Equal(DbType.Decimal, MssqlCell<decimal>.CachedDbType);
        Assert.Equal(DbType.Boolean, MssqlCell<bool>.CachedDbType);
        Assert.Equal(DbType.String, MssqlCell<string>.CachedDbType);
        Assert.Equal(DbType.StringFixedLength, MssqlCell<char>.CachedDbType);
        Assert.Equal(DbType.Guid, MssqlCell<Guid>.CachedDbType);
        Assert.Equal(DbType.Binary, MssqlCell<byte[]>.CachedDbType);
        Assert.Equal(DbType.DateTime, MssqlCell<DateTime>.CachedDbType);
        Assert.Equal(DbType.DateTimeOffset, MssqlCell<DateTimeOffset>.CachedDbType);
        Assert.Equal(DbType.Date, MssqlCell<DateOnly>.CachedDbType);
        Assert.Equal(DbType.Time, MssqlCell<TimeOnly>.CachedDbType);
        Assert.Equal(DbType.Time, MssqlCell<TimeSpan>.CachedDbType);
        Assert.Equal(DbType.Int16, MssqlCell<EMssqlTestTier>.CachedDbType);

        var nullCell = MssqlCellDynamicFactory.Create(typeof(Guid?), DBNull.Value, "uniqueidentifier", false);
        Assert.Equal(DbType.Guid, nullCell.DbType);
        Assert.Null(nullCell.ValueAsObject);
    }

    [Fact]
    public void MssqlMappingExtensions_DirectILEmit_ShouldCacheAndDistinguishColumnOrder()
    {
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["id"] = new("id", typeof(Guid), "uniqueidentifier", true),
            ["name"] = new("name", typeof(string), "nvarchar", false),
            ["amount"] = new("amount", typeof(decimal), "decimal", false)
        };
        var mapOrder1 = new Dictionary<string, int> { ["id"] = 0, ["name"] = 1, ["amount"] = 2 };
        var mapOrder2 = new Dictionary<string, int> { ["id"] = 2, ["name"] = 0, ["amount"] = 1 };

        var m1 = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, mapOrder1);
        var m2 = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, mapOrder1);
        var mDifferentOrder = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, mapOrder2);

        Assert.Same(m1, m2);
        Assert.NotSame(m1, mDifferentOrder);

        var gid = Guid.NewGuid();
        var cells1 = m1(new object[] { gid, "order1", 12.34m });
        var cells2 = mDifferentOrder(new object[] { "order2", 56.78m, gid });
        Assert.Equal(gid, cells1["id"].ValueAsObject);
        Assert.Equal("order2", cells2["name"].ValueAsObject);
        Assert.Equal(56.78m, cells2["amount"].ValueAsObject);

        // ColumnMapper cache & execution
        var colMapper1 = MssqlMappingExtensions.GetOrCreateColumnMapper("amount", schemaMap, mapOrder1);
        var colMapper2 = MssqlMappingExtensions.GetOrCreateColumnMapper("amount", schemaMap, mapOrder1);
        Assert.Same(colMapper1, colMapper2);

        var rows = new List<object[]>
        {
            new object[] { gid, "r1", 10.5m },
            new object[] { gid, "r2", 20.5m }
        };
        var colResult = colMapper1(rows);
        Assert.Equal(10.5m, colResult[0].ValueAsObject);
        Assert.Equal(20.5m, colResult[1].ValueAsObject);

        // Concurrent thread safety
        var exceptions = new ConcurrentBag<Exception>();
        Parallel.For(0, 20, t =>
        {
            try
            {
                var mapper = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, mapOrder1);
                for (int i = 0; i < 200; i++)
                {
                    var id = Guid.NewGuid();
                    var c = mapper(new object[] { id, $"m_{t}_{i}", (decimal)i });
                    if (!id.Equals(c["id"].ValueAsObject) || (decimal)i != (decimal)c["amount"].ValueAsObject!)
                        throw new InvalidOperationException("Corrupted MSSQL concurrent mapping");
                }
            }
            catch (Exception ex) { exceptions.Add(ex); }
        });
        Assert.Empty(exceptions);
    }

    [Fact]
    public void Mssql_ToObject_ShouldMapAllDataTypesAndNulls()
    {
        var guid = Guid.NewGuid();
        var dt2 = new DateTime(2026, 12, 6, 9, 15, 0, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 9, 15, 0, TimeSpan.FromHours(7));
        var dateOnly = new DateOnly(2026, 12, 6);
        var timeOnly = new TimeOnly(9, 15, 30);
        var duration = TimeSpan.FromSeconds(3661);
        var bytes = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var meta = new MssqlMetadataDto { Tenant = "sqlsrv", Quota = 1000, Features = ["ha", "dr"] };

        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_sbyte"] = new("col_sbyte", typeof(short), "smallint", false),
            ["col_smallint"] = new("col_smallint", typeof(short), "smallint", false),
            ["col_int"] = new("col_int", typeof(int), "int", false),
            ["col_bigint"] = new("col_bigint", typeof(long), "bigint", false),
            ["col_tinyint"] = new("col_tinyint", typeof(byte), "tinyint", false),
            ["col_ushort"] = new("col_ushort", typeof(int), "int", false),
            ["col_uint"] = new("col_uint", typeof(long), "bigint", false),
            ["col_ulong"] = new("col_ulong", typeof(decimal), "decimal", false),
            ["col_real"] = new("col_real", typeof(float), "real", false),
            ["col_float"] = new("col_float", typeof(double), "float", false),
            ["col_decimal"] = new("col_decimal", typeof(decimal), "decimal", false),
            ["col_bit"] = new("col_bit", typeof(bool), "bit", false),
            ["col_nvarchar"] = new("col_nvarchar", typeof(string), "nvarchar", false),
            ["col_nchar"] = new("col_nchar", typeof(string), "nchar", false),
            ["col_uid"] = new("col_uid", typeof(Guid), "uniqueidentifier", true),
            ["col_datetime2"] = new("col_datetime2", typeof(DateTime), "datetime2", false),
            ["col_datetimeoffset"] = new("col_datetimeoffset", typeof(DateTimeOffset), "datetimeoffset", false),
            ["col_date"] = new("col_date", typeof(DateOnly), "date", false),
            ["col_time"] = new("col_time", typeof(TimeOnly), "time", false),
            ["col_duration"] = new("col_duration", typeof(TimeSpan), "time", false),
            ["col_varbinary"] = new("col_varbinary", typeof(byte[]), "varbinary", false),
            ["col_tier"] = new("col_tier", typeof(short), "smallint", false),
            ["col_nullable_int"] = new("col_nullable_int", typeof(int?), "int", false),
            ["col_nullable_guid"] = new("col_nullable_guid", typeof(Guid?), "uniqueidentifier", false),
            ["col_tags"] = new("col_tags", typeof(string), "nvarchar", false),
            ["col_json"] = new("col_json", typeof(string), "nvarchar", false)
        };
        var nameToIndexMap = schemaMap.Keys.Select((k, idx) => (k, idx)).ToDictionary(x => x.k, x => x.idx);
        var mapper = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, nameToIndexMap);

        var rowValues = new object?[]
        {
            (short)-9, (short)-500, 123456, 9999999999L,
            (byte)240, 61000, 3500000000L, 12345678901234567890m,
            2.25f, 9.81, 456.78m, true, "mssql_ok", "M",
            guid, dt2, dto, dateOnly, timeOnly, duration,
            bytes, (short)EMssqlTestTier.Pro, DBNull.Value, null,
            "[\"tag1\",\"tag2\"]", JsonSerializer.Serialize(meta)
        };

        var rowWrapper = new MssqlRowWrapper(rowValues!, mapper);
        var table = new MockTableWrapper([rowWrapper]);
        var mapped = table.ToFirstOrDefault<MssqlAllTypesRModel>();

        Assert.NotNull(mapped);
        Assert.Equal((sbyte)-9, mapped!.ColSByte);
        Assert.Equal((short)-500, mapped.ColSmallInt);
        Assert.Equal(123456, mapped.ColInt);
        Assert.Equal(9999999999L, mapped.ColBigInt);
        Assert.Equal((byte)240, mapped.ColTinyInt);
        Assert.Equal((ushort)61000, mapped.ColUShort);
        Assert.Equal(3500000000u, mapped.ColUInt);
        Assert.Equal(12345678901234567890ul, mapped.ColULong);
        Assert.Equal(2.25f, mapped.ColReal);
        Assert.Equal(9.81, mapped.ColFloat);
        Assert.Equal(456.78m, mapped.ColDecimal);
        Assert.True(mapped.ColBit);
        Assert.Equal("mssql_ok", mapped.ColNVarChar);
        Assert.Equal('M', mapped.ColNChar);
        Assert.Equal(guid, mapped.ColUniqueIdentifier);
        Assert.Equal(dt2, mapped.ColDateTime2);
        Assert.Equal(dto, mapped.ColDateTimeOffset);
        Assert.Equal(dateOnly, mapped.ColDate);
        Assert.Equal(timeOnly, mapped.ColTime);
        Assert.Equal(duration, mapped.ColDuration);
        Assert.Equal(bytes, mapped.ColVarBinary);
        Assert.Equal(EMssqlTestTier.Pro, mapped.ColTier);
        Assert.Null(mapped.ColNullableInt);
        Assert.Null(mapped.ColNullableGuid);
        Assert.Equal(["tag1", "tag2"], mapped.ColTags!);
        Assert.NotNull(mapped.ColJson);
        Assert.Equal("sqlsrv", mapped.ColJson!.Tenant);
        Assert.Equal(1000, mapped.ColJson.Quota);
    }

    [Fact]
    public void Mssql_DynamicILEmit_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.NewGuid();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_uid"] = new("col_uid", typeof(Guid), "uniqueidentifier", true),
            ["col_nvarchar"] = new("col_nvarchar", typeof(string), "nvarchar", false),
            ["col_int"] = new("col_int", typeof(int), "int", false),
            ["col_bit"] = new("col_bit", typeof(bool), "bit", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_uid"] = 0, ["col_nvarchar"] = 1, ["col_int"] = 2, ["col_bit"] = 3
        };

        var mapper = MssqlMappingExtensions.GetOrCreateRowMapper(schemaMap, nameToIndexMap);
        var rowWrapper = new MssqlRowWrapper(new object[] { guid, "bench", 888, true }, mapper);
        var table = new MockTableWrapper([rowWrapper]);

        for (int i = 0; i < 100; i++)
            _ = table.ToList<MssqlAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<MssqlAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColUniqueIdentifier != guid)
                throw new InvalidOperationException("MSSQL benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] MSSQL IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }

    [Fact]
    public void MssqlMappingExtensions_SameColumnNameDifferentTypes_ShouldIsolateCache()
    {
        var intSchema = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["dyn_col"] = new("dyn_col", typeof(int), "int", false)
        };
        var strSchema = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["dyn_col"] = new("dyn_col", typeof(string), "nvarchar", false)
        };
        var nameMap = new Dictionary<string, int> { ["dyn_col"] = 0 };

        var intMapper = MssqlMappingExtensions.GetOrCreateRowMapper(intSchema, nameMap);
        var strMapper = MssqlMappingExtensions.GetOrCreateRowMapper(strSchema, nameMap);
        Assert.NotSame(intMapper, strMapper);

        var intCells = intMapper([42]);
        var strCells = strMapper(["hello_mssql"]);
        Assert.Equal(42, intCells["dyn_col"].ValueAsObject);
        Assert.Equal("hello_mssql", strCells["dyn_col"].ValueAsObject);
        Assert.Equal(DbType.Int32, intCells["dyn_col"].DbType);
        Assert.Equal(DbType.String, strCells["dyn_col"].DbType);
    }
}
