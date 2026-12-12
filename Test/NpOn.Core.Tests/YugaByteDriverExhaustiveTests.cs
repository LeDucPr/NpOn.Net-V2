using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.NpOn.PostgresExtCm.Results;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Results;
using Common.Infrastructures.NpOn.YugaByteExtCm.Sql;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region YugaByte Test Models

public enum EYugaByteTestMode
{
    ReadOnly = 0,
    ReadWrite = 1,
    ClusterAdmin = 2
}

public class YugaByteClusterMetaDto
{
    public string Zone { get; set; } = string.Empty;
    public int ReplicationFactor { get; set; }
    public List<string> Nodes { get; set; } = new();
}

public sealed record YugaByteAllTypesRModel : NpOnBaseGrpcObject
{
    public sbyte ColSByte { get; set; }
    public short ColSmallInt { get; set; }
    public int ColInt { get; set; }
    public long ColBigInt { get; set; }
    public byte ColByte { get; set; }
    public ushort ColUShort { get; set; }
    public uint ColUInt { get; set; }
    public ulong ColULong { get; set; }
    public float ColReal { get; set; }
    public double ColDouble { get; set; }
    public decimal ColNumeric { get; set; }
    public bool ColBool { get; set; }
    public string? ColText { get; set; }
    public char ColChar { get; set; }
    public Guid ColUuid { get; set; }
    public DateTime ColTimestampTz { get; set; }
    public DateTimeOffset ColDateTimeOffset { get; set; }
    public DateOnly ColDate { get; set; }
    public TimeOnly ColTime { get; set; }
    public TimeSpan ColInterval { get; set; }
    public byte[]? ColBytea { get; set; }
    public EYugaByteTestMode ColMode { get; set; }
    public int? ColNullableInt { get; set; }
    public Guid? ColNullableGuid { get; set; }
    public string[]? ColTextArray { get; set; }
    public int[]? ColIntArray { get; set; }
    public YugaByteClusterMetaDto? ColJsonb { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public YugaByteAllTypesRModel()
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
        FieldMap[nameof(ColByte)] = "col_byte";
        FieldMap[nameof(ColUShort)] = "col_ushort";
        FieldMap[nameof(ColUInt)] = "col_uint";
        FieldMap[nameof(ColULong)] = "col_ulong";
        FieldMap[nameof(ColReal)] = "col_real";
        FieldMap[nameof(ColDouble)] = "col_double";
        FieldMap[nameof(ColNumeric)] = "col_numeric";
        FieldMap[nameof(ColBool)] = "col_bool";
        FieldMap[nameof(ColText)] = "col_text";
        FieldMap[nameof(ColChar)] = "col_char";
        FieldMap[nameof(ColUuid)] = "col_uuid";
        FieldMap[nameof(ColTimestampTz)] = "col_timestamptz";
        FieldMap[nameof(ColDateTimeOffset)] = "col_datetimeoffset";
        FieldMap[nameof(ColDate)] = "col_date";
        FieldMap[nameof(ColTime)] = "col_time";
        FieldMap[nameof(ColInterval)] = "col_interval";
        FieldMap[nameof(ColBytea)] = "col_bytea";
        FieldMap[nameof(ColMode)] = "col_mode";
        FieldMap[nameof(ColNullableInt)] = "col_nullable_int";
        FieldMap[nameof(ColNullableGuid)] = "col_nullable_guid";
        FieldMap[nameof(ColTextArray)] = "col_text_array";
        FieldMap[nameof(ColIntArray)] = "col_int_array";
        FieldMap[nameof(ColJsonb)] = "col_jsonb";
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
public class YugaByteDriverExhaustiveTests(ITestOutputHelper output)
{
    [Fact]
    public void YugaByteDriver_ConnectionStringAndCommand_ShouldConfigureClusterProperly()
    {
        // Multi-host raw string normalization
        var builtRaw = YugaByteDriver.BuildConnectionString("10.0.0.1:5433; 10.0.0.2:5433, 10.0.0.3:5433");
        Assert.Contains("Host=10.0.0.1:5433,10.0.0.2:5433,10.0.0.3:5433;", builtRaw);
        Assert.Contains("Database=yugabyte;", builtRaw);
        Assert.Contains("Load Balance Hosts=true;", builtRaw);
        Assert.True(new NpgsqlConnectionStringBuilder(builtRaw).LoadBalanceHosts);

        // Standard Npgsql connection string should append Load Balance Hosts=true once
        var builtStd = YugaByteDriver.BuildConnectionString("Host=yb1,yb2;Port=5433;Database=app;Username=yb");
        Assert.EndsWith(";Load Balance Hosts=true;", builtStd);
        Assert.True(new NpgsqlConnectionStringBuilder(builtStd).LoadBalanceHosts);

        string hardenedStd = YugaByteDriver.HardenConnectionString(builtStd);
        Assert.True(new NpgsqlConnectionStringBuilder(hardenedStd).LoadBalanceHosts);

        // Already having Load Balance Hosts (spaced or non-spaced) should not duplicate it and must preserve false
        var builtExisting = YugaByteDriver.BuildConnectionString("Host=yb1;Load Balance Hosts=false;");
        Assert.Equal("Host=yb1;Load Balance Hosts=false;", builtExisting);
        Assert.False(new NpgsqlConnectionStringBuilder(builtExisting).LoadBalanceHosts);

        var builtNoSpace = YugaByteDriver.BuildConnectionString("Host=yb1;LoadBalanceHosts=false;");
        Assert.Equal("Host=yb1;LoadBalanceHosts=false;", builtNoSpace);
        Assert.False(new NpgsqlConnectionStringBuilder(builtNoSpace).LoadBalanceHosts);

        // Command creation
        var cmd = YugaByteCommand.Create("SELECT * FROM users WHERE id = @id");
        Assert.Equal(EDb.YugaBytePg, cmd.DataBaseType);
        Assert.Equal("SELECT * FROM users WHERE id = @id", cmd.CommandText);

        // ResultSetWrapper null reader safety
        var nullWrapper = new YugaByteResultSetWrapper(null);
        Assert.False(nullWrapper.Status);

        var defaultWrapper = new YugaByteResultSetWrapper();
        Assert.Equal(0, defaultWrapper.ActiveRowCount);
    }

    [Fact]
    public void YugaByte_InheritedPostgresUtils_ShouldNormalizeAllYsqlDataTypes()
    {
        // Null & DBNull
        Assert.Equal((DBNull.Value, NpgsqlDbType.Unknown), PostgresUtils.NormalizeForNpgsql(null));
        Assert.Equal((DBNull.Value, NpgsqlDbType.Unknown), PostgresUtils.NormalizeForNpgsql(DBNull.Value));

        // Signed / unsigned integers & floats
        Assert.Equal(NpgsqlDbType.Smallint, PostgresUtils.NormalizeForNpgsql((sbyte)-8).DbType);
        Assert.Equal(NpgsqlDbType.Smallint, PostgresUtils.NormalizeForNpgsql((short)-100).DbType);
        Assert.Equal(NpgsqlDbType.Integer, PostgresUtils.NormalizeForNpgsql(42).DbType);
        Assert.Equal(NpgsqlDbType.Bigint, PostgresUtils.NormalizeForNpgsql(123456789012L).DbType);
        Assert.Equal(NpgsqlDbType.Smallint, PostgresUtils.NormalizeForNpgsql((byte)200).DbType);
        Assert.Equal(NpgsqlDbType.Integer, PostgresUtils.NormalizeForNpgsql((ushort)60000).DbType);
        Assert.Equal(NpgsqlDbType.Bigint, PostgresUtils.NormalizeForNpgsql(3500000000u).DbType);
        Assert.Equal(NpgsqlDbType.Numeric, PostgresUtils.NormalizeForNpgsql(18000000000000000000ul).DbType);
        Assert.Equal(NpgsqlDbType.Real, PostgresUtils.NormalizeForNpgsql(1.5f).DbType);
        Assert.Equal(NpgsqlDbType.Double, PostgresUtils.NormalizeForNpgsql(2.5d).DbType);
        Assert.Equal(NpgsqlDbType.Numeric, PostgresUtils.NormalizeForNpgsql(99.95m).DbType);

        // Temporal (UTC/Local/Unspecified)
        var unspec = new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Unspecified);
        var (valUnspec, typeUnspec) = PostgresUtils.NormalizeForNpgsql(unspec);
        Assert.Equal(NpgsqlDbType.TimestampTz, typeUnspec);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)valUnspec!).Kind);

        var local = new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Local);
        var (valLocal, _) = PostgresUtils.NormalizeForNpgsql(local);
        Assert.Equal(local.ToUniversalTime(), valLocal);

        Assert.Equal(NpgsqlDbType.TimestampTz, PostgresUtils.NormalizeForNpgsql(DateTimeOffset.UtcNow).DbType);
        Assert.Equal(NpgsqlDbType.Date, PostgresUtils.NormalizeForNpgsql(new DateOnly(2026, 12, 6)).DbType);
        Assert.Equal(NpgsqlDbType.Time, PostgresUtils.NormalizeForNpgsql(new TimeOnly(10, 20, 30)).DbType);
        Assert.Equal(NpgsqlDbType.Interval, PostgresUtils.NormalizeForNpgsql(TimeSpan.FromMinutes(30)).DbType);

        // Enum, Arrays, Complex Object -> Jsonb
        var (enumVal, enumType) = PostgresUtils.NormalizeForNpgsql(EYugaByteTestMode.ClusterAdmin);
        Assert.Equal(2, enumVal);
        Assert.Equal(NpgsqlDbType.Integer, enumType);

        Assert.Equal(NpgsqlDbType.Array | NpgsqlDbType.Text, PostgresUtils.NormalizeForNpgsql(new[] { "a", "b" }).DbType);
        Assert.Equal(NpgsqlDbType.Bytea, PostgresUtils.NormalizeForNpgsql(new byte[] { 1, 2 }).DbType);

        var meta = new YugaByteClusterMetaDto { Zone = "az-1", ReplicationFactor = 3, Nodes = ["n1", "n2", "n3"] };
        var (jsonVal, jsonType) = PostgresUtils.NormalizeForNpgsql(meta);
        Assert.Equal(NpgsqlDbType.Jsonb, jsonType);
        Assert.Contains("\"Zone\":\"az-1\"", (string)jsonVal!);
    }

    [Fact]
    public void YugaByte_InheritedILEmitRowAndColumnMapper_ShouldCacheAndBeThreadSafe()
    {
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["id"] = new("id", typeof(Guid), "uuid", true),
            ["zone"] = new("zone", typeof(string), "text", false),
            ["rf"] = new("rf", typeof(int), "int4", false)
        };
        var nameToIndexMap = new Dictionary<string, int> { ["id"] = 0, ["zone"] = 1, ["rf"] = 2 };

        var mapper1 = PostgresMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var mapper2 = PostgresMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        Assert.Same(mapper1, mapper2);

        var colMapper1 = PostgresMappingExtensions.CreateColumnMapper("rf", schemaMap, nameToIndexMap);
        var colMapper2 = PostgresMappingExtensions.CreateColumnMapper("rf", schemaMap, nameToIndexMap);
        Assert.Same(colMapper1, colMapper2);

        var exceptions = new ConcurrentBag<Exception>();
        Parallel.For(0, 20, t =>
        {
            try
            {
                var mapper = PostgresMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
                for (int i = 0; i < 200; i++)
                {
                    var gid = Guid.NewGuid();
                    var cells = mapper(new object[] { gid, $"az_{t}_{i}", i });
                    if (!gid.Equals(cells["id"].ValueAsObject) || i != (int)cells["rf"].ValueAsObject!)
                        throw new InvalidOperationException("Corrupted YugaByte concurrent mapping");
                }
            }
            catch (Exception ex) { exceptions.Add(ex); }
        });
        Assert.Empty(exceptions);
    }

    [Fact]
    public void YugaByte_ToObject_ShouldMapAllDataTypesAndNulls()
    {
        var guid = Guid.NewGuid();
        var utcNow = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var dateOnly = new DateOnly(2026, 12, 6);
        var timeOnly = new TimeOnly(15, 10, 5);
        var interval = TimeSpan.FromHours(3);
        var bytea = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE };
        var meta = new YugaByteClusterMetaDto { Zone = "us-west-2a", ReplicationFactor = 3, Nodes = ["yb-0", "yb-1"] };

        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_sbyte"] = new("col_sbyte", typeof(short), "int2", false),
            ["col_smallint"] = new("col_smallint", typeof(short), "int2", false),
            ["col_int"] = new("col_int", typeof(int), "int4", false),
            ["col_bigint"] = new("col_bigint", typeof(long), "int8", false),
            ["col_byte"] = new("col_byte", typeof(short), "int2", false),
            ["col_ushort"] = new("col_ushort", typeof(int), "int4", false),
            ["col_uint"] = new("col_uint", typeof(long), "int8", false),
            ["col_ulong"] = new("col_ulong", typeof(decimal), "numeric", false),
            ["col_real"] = new("col_real", typeof(float), "float4", false),
            ["col_double"] = new("col_double", typeof(double), "float8", false),
            ["col_numeric"] = new("col_numeric", typeof(decimal), "numeric", false),
            ["col_bool"] = new("col_bool", typeof(bool), "bool", false),
            ["col_text"] = new("col_text", typeof(string), "text", false),
            ["col_char"] = new("col_char", typeof(char), "bpchar", false),
            ["col_uuid"] = new("col_uuid", typeof(Guid), "uuid", true),
            ["col_timestamptz"] = new("col_timestamptz", typeof(DateTime), "timestamptz", false),
            ["col_datetimeoffset"] = new("col_datetimeoffset", typeof(DateTimeOffset), "timestamptz", false),
            ["col_date"] = new("col_date", typeof(DateOnly), "date", false),
            ["col_time"] = new("col_time", typeof(TimeOnly), "time", false),
            ["col_interval"] = new("col_interval", typeof(TimeSpan), "interval", false),
            ["col_bytea"] = new("col_bytea", typeof(byte[]), "bytea", false),
            ["col_mode"] = new("col_mode", typeof(int), "int4", false),
            ["col_nullable_int"] = new("col_nullable_int", typeof(int?), "int4", false),
            ["col_nullable_guid"] = new("col_nullable_guid", typeof(Guid?), "uuid", false),
            ["col_text_array"] = new("col_text_array", typeof(string[]), "_text", false),
            ["col_int_array"] = new("col_int_array", typeof(int[]), "_int4", false),
            ["col_jsonb"] = new("col_jsonb", typeof(string), "jsonb", false)
        };
        var nameToIndexMap = schemaMap.Keys.Select((k, idx) => (k, idx)).ToDictionary(x => x.k, x => x.idx);
        var mapper = PostgresMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);

        var rowValues = new object?[]
        {
            (short)-22, (short)-4000, 55555, 7777777777L,
            (short)180, 44444, 2900000000L, 14000000000000000000m,
            3.25f, 1.6180339, 888.88m, true, "yugabyte_ok", 'Y',
            guid, utcNow, dto, dateOnly, timeOnly, interval,
            bytea, (int)EYugaByteTestMode.ReadWrite, DBNull.Value, null,
            new[] { "yb1", "yb2" }, new[] { 1, 2, 3 }, JsonSerializer.Serialize(meta)
        };

        var rowWrapper = new PostgresRowWrapper(rowValues!, mapper);
        var table = new MockTableWrapper([rowWrapper]);
        var mapped = table.ToFirstOrDefault<YugaByteAllTypesRModel>();

        Assert.NotNull(mapped);
        Assert.Equal((sbyte)-22, mapped!.ColSByte);
        Assert.Equal((short)-4000, mapped.ColSmallInt);
        Assert.Equal(55555, mapped.ColInt);
        Assert.Equal(7777777777L, mapped.ColBigInt);
        Assert.Equal((byte)180, mapped.ColByte);
        Assert.Equal((ushort)44444, mapped.ColUShort);
        Assert.Equal(2900000000u, mapped.ColUInt);
        Assert.Equal(14000000000000000000ul, mapped.ColULong);
        Assert.Equal(3.25f, mapped.ColReal);
        Assert.Equal(1.6180339, mapped.ColDouble);
        Assert.Equal(888.88m, mapped.ColNumeric);
        Assert.True(mapped.ColBool);
        Assert.Equal("yugabyte_ok", mapped.ColText);
        Assert.Equal('Y', mapped.ColChar);
        Assert.Equal(guid, mapped.ColUuid);
        Assert.Equal(utcNow, mapped.ColTimestampTz);
        Assert.Equal(dto, mapped.ColDateTimeOffset);
        Assert.Equal(dateOnly, mapped.ColDate);
        Assert.Equal(timeOnly, mapped.ColTime);
        Assert.Equal(interval, mapped.ColInterval);
        Assert.Equal(bytea, mapped.ColBytea);
        Assert.Equal(EYugaByteTestMode.ReadWrite, mapped.ColMode);
        Assert.Null(mapped.ColNullableInt);
        Assert.Null(mapped.ColNullableGuid);
        Assert.Equal(["yb1", "yb2"], mapped.ColTextArray!);
        Assert.Equal([1, 2, 3], mapped.ColIntArray!);
        Assert.NotNull(mapped.ColJsonb);
        Assert.Equal("us-west-2a", mapped.ColJsonb!.Zone);
        Assert.Equal(3, mapped.ColJsonb.ReplicationFactor);
    }

    [Fact]
    public void YugaByte_DynamicILEmit_10000Iterations_ShouldHaveZeroGen2Leak()
    {
        const int iterations = 10_000;
        var guid = Guid.NewGuid();
        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>
        {
            ["col_uuid"] = new("col_uuid", typeof(Guid), "uuid", true),
            ["col_text"] = new("col_text", typeof(string), "text", false),
            ["col_int"] = new("col_int", typeof(int), "int4", false),
            ["col_bool"] = new("col_bool", typeof(bool), "bool", false)
        };
        var nameToIndexMap = new Dictionary<string, int>
        {
            ["col_uuid"] = 0, ["col_text"] = 1, ["col_int"] = 2, ["col_bool"] = 3
        };

        var mapper = PostgresMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        var rowWrapper = new PostgresRowWrapper(new object[] { guid, "yb_bench", 555, true }, mapper);
        var table = new MockTableWrapper([rowWrapper]);

        for (int i = 0; i < 100; i++)
            _ = table.ToList<YugaByteAllTypesRModel>();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var list = table.ToList<YugaByteAllTypesRModel>();
            if (list == null || list.Count != 1 || list[0]!.ColUuid != guid)
                throw new InvalidOperationException("YugaByte benchmark mapping mismatch");
        }
        sw.Stop();

        int gen0Delta = GC.CollectionCount(0) - gen0Start;
        int gen1Delta = GC.CollectionCount(1) - gen1Start;
        int gen2Delta = GC.CollectionCount(2) - gen2Start;
        double opsPerSec = Math.Round(iterations / (sw.Elapsed.TotalMilliseconds / 1000.0), 0);

        output.WriteLine($"[BENCHMARK] YugaByte IL Emit ({iterations:N0} iters): {sw.Elapsed.TotalMilliseconds:F2} ms | {opsPerSec:N0} ops/s | Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}");

        Assert.Equal(0, gen2Delta);
        Assert.InRange(gen1Delta, 0, 2);
        Assert.True(opsPerSec >= 10_000, $"Throughput {opsPerSec} ops/sec is below 10,000 ops/sec");
    }
}
