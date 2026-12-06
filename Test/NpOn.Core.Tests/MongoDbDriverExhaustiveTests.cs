using System.Data;
using System.Diagnostics;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.NpOn.MongoDbExtCm.Results;
using MongoDB.Bson;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public enum EMongoTestStatus
{
    Inactive = 0,
    Active = 1,
    Archived = 2
}

public class MongoNestedProfileDto
{
    public string Nickname { get; set; } = string.Empty;
    public int Level { get; set; }
    public List<string> Badges { get; set; } = new();
}

public class MongoAllTypesModel
{
    public string Id { get; set; } = string.Empty;
    public int IntVal { get; set; }
    public long LongVal { get; set; }
    public short ShortVal { get; set; }
    public byte ByteVal { get; set; }
    public sbyte SByteVal { get; set; }
    public double DoubleVal { get; set; }
    public float FloatVal { get; set; }
    public decimal DecimalVal { get; set; }
    public bool BoolVal { get; set; }
    public string StringVal { get; set; } = string.Empty;
    public Guid GuidVal { get; set; }
    public byte[] BinaryVal { get; set; } = [];
    public DateTime DateTimeVal { get; set; }
    public DateTimeOffset TimestampVal { get; set; }
    public DateOnly DateOnlyVal { get; set; }
    public TimeOnly TimeOnlyVal { get; set; }
    public TimeSpan TimeSpanVal { get; set; }
    public EMongoTestStatus Status { get; set; }
    public int? NullableInt { get; set; }
    public Guid? NullableGuid { get; set; }
    public string? NullableString { get; set; }
    public string[] StringArray { get; set; } = [];
    public int[] IntArray { get; set; } = [];
    public List<string> StringList { get; set; } = new();
    public HashSet<int> IntSet { get; set; } = new();
    public MongoNestedProfileDto? JsonProfile { get; set; }
}

public class MongoBenchModel
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public decimal Amount { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Collection("DriverGcBenchmarks")]
public class MongoDbDriverExhaustiveTests
{
    private readonly ITestOutputHelper _output;

    public MongoDbDriverExhaustiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void MongoDbUtils_GetDotNetType_And_ToDbType_ShouldMapAllTypes()
    {
        Assert.Equal(typeof(double), MongoDbUtils.GetDotNetType(BsonType.Double));
        Assert.Equal(typeof(string), MongoDbUtils.GetDotNetType(BsonType.String));
        Assert.Equal(typeof(ObjectId), MongoDbUtils.GetDotNetType(BsonType.ObjectId));
        Assert.Equal(typeof(bool), MongoDbUtils.GetDotNetType(BsonType.Boolean));
        Assert.Equal(typeof(DateTime), MongoDbUtils.GetDotNetType(BsonType.DateTime));
        Assert.Equal(typeof(DateTimeOffset), MongoDbUtils.GetDotNetType(BsonType.Timestamp));
        Assert.Equal(typeof(int), MongoDbUtils.GetDotNetType(BsonType.Int32));
        Assert.Equal(typeof(long), MongoDbUtils.GetDotNetType(BsonType.Int64));
        Assert.Equal(typeof(decimal), MongoDbUtils.GetDotNetType(BsonType.Decimal128));
        Assert.Equal(typeof(byte[]), MongoDbUtils.GetDotNetType(BsonType.Binary));
        Assert.Equal(typeof(string), MongoDbUtils.GetDotNetType(BsonType.RegularExpression));
        Assert.Equal(typeof(string), MongoDbUtils.GetDotNetType(BsonType.JavaScript));
        Assert.Equal(typeof(string), MongoDbUtils.GetDotNetType(BsonType.Symbol));
        Assert.Equal(typeof(MongoResultSetWrapper), MongoDbUtils.GetDotNetType(BsonType.Document));
        Assert.Equal(typeof(object), MongoDbUtils.GetDotNetType(BsonType.Array));
        Assert.Equal("Decimal128", MongoDbUtils.GetBsonTypeName(BsonType.Decimal128));

        Assert.Equal(DbType.Int32, typeof(int).ToDbType());
        Assert.Equal(DbType.Int32, typeof(int?).ToDbType());
        Assert.Equal(DbType.Int32, typeof(EMongoTestStatus).ToDbType());
        Assert.Equal(DbType.Int32, typeof(EMongoTestStatus?).ToDbType());
        Assert.Equal(DbType.Decimal, typeof(decimal).ToDbType());
        Assert.Equal(DbType.Guid, typeof(Guid).ToDbType());
        Assert.Equal(DbType.Binary, typeof(byte[]).ToDbType());
        Assert.Equal(DbType.Date, typeof(DateOnly).ToDbType());
        Assert.Equal(DbType.Time, typeof(TimeOnly).ToDbType());
        Assert.Equal(DbType.Time, typeof(TimeSpan).ToDbType());
        Assert.Equal(DbType.DateTimeOffset, typeof(DateTimeOffset).ToDbType());
    }

    [Fact]
    public void MongoDbUtils_ConvertBsonValue_ShouldHandleAllBsonTypesAndNullSafety()
    {
        var guid = Guid.NewGuid();
        var oid = ObjectId.GenerateNewId();
        var utcNow = new DateTime(2026, 12, 6, 10, 30, 0, DateTimeKind.Utc);
        var rawBytes = new byte[] { 1, 2, 3, 4, 5 };

        Assert.Null(MongoDbUtils.ConvertBsonValue(null));
        Assert.Null(MongoDbUtils.ConvertBsonValue(BsonNull.Value));
        Assert.Null(MongoDbUtils.ConvertBsonValue(BsonUndefined.Value));

        Assert.Equal(42, MongoDbUtils.ConvertBsonValue(new BsonInt32(42)));
        Assert.Equal(9876543210L, MongoDbUtils.ConvertBsonValue(new BsonInt64(9876543210L)));
        Assert.Equal(3.14159, MongoDbUtils.ConvertBsonValue(new BsonDouble(3.14159)));
        Assert.Equal(true, MongoDbUtils.ConvertBsonValue(BsonBoolean.True));
        Assert.Equal("hello", MongoDbUtils.ConvertBsonValue(new BsonString("hello")));
        Assert.Equal(12345.6789m, MongoDbUtils.ConvertBsonValue(new BsonDecimal128(12345.6789m)));
        Assert.Equal(oid, MongoDbUtils.ConvertBsonValue(new BsonObjectId(oid)));
        Assert.Equal(utcNow, MongoDbUtils.ConvertBsonValue(new BsonDateTime(utcNow)));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), MongoDbUtils.ConvertBsonValue(new BsonTimestamp(1700000000, 1)));
        Assert.Equal(rawBytes, MongoDbUtils.ConvertBsonValue(new BsonBinaryData(rawBytes, BsonBinarySubType.Binary)));
        Assert.Equal(guid, MongoDbUtils.ConvertBsonValue(new BsonBinaryData(guid, GuidRepresentation.Standard)));
        Assert.Equal("/^abc/i", MongoDbUtils.ConvertBsonValue(new BsonRegularExpression("^abc", "i")));
        Assert.Equal("return 1;", MongoDbUtils.ConvertBsonValue(new BsonJavaScript("return 1;")));
        Assert.Equal("sym_val", MongoDbUtils.ConvertBsonValue(BsonSymbolTable.Lookup("sym_val")));

        // Primitive BsonArray -> object?[]
        var primArr = MongoDbUtils.ConvertBsonValue(new BsonArray { "a", "b", "c" });
        var objArr = Assert.IsType<object?[]>(primArr);
        Assert.Equal(new object?[] { "a", "b", "c" }, objArr);

        // Nested BsonDocument -> MongoResultSetWrapper
        var nestedDoc = MongoDbUtils.ConvertBsonValue(new BsonDocument { { "k", "v" } });
        var nestedWrapper = Assert.IsType<MongoResultSetWrapper>(nestedDoc);
        Assert.True(nestedWrapper.Status);
        Assert.Single(nestedWrapper.Rows);

        // Array of BsonDocuments -> MongoResultSetWrapper
        var docArr = MongoDbUtils.ConvertBsonValue(new BsonArray
        {
            new BsonDocument { { "name", "doc1" } },
            new BsonDocument { { "name", "doc2" } }
        });
        var docArrWrapper = Assert.IsType<MongoResultSetWrapper>(docArr);
        Assert.True(docArrWrapper.Status);
        Assert.Equal(2, docArrWrapper.Rows.Count);
    }

    [Fact]
    public void MongoResultSetWrapper_NullAndEmptyDocuments_ShouldHandleSafely()
    {
        var nullWrapper = new MongoResultSetWrapper(null);
        Assert.False(nullWrapper.Status);
        Assert.Empty(nullWrapper.Rows);
        Assert.Empty(nullWrapper.Columns);

        var emptyWrapper = new MongoResultSetWrapper(new List<BsonDocument>());
        Assert.True(emptyWrapper.Status);
        Assert.Empty(emptyWrapper.Rows);
        Assert.Empty(emptyWrapper.Columns);
        Assert.Null(emptyWrapper.ToFirstOrDefault<MongoBenchModel>());
    }

    [Fact]
    public void MongoResultSetWrapper_AllDataTypes_And_DynamicILEmit_ToObject_ShouldMapAccurately()
    {
        var oid = ObjectId.GenerateNewId();
        var guid = Guid.NewGuid();
        var utcNow = new DateTime(2026, 12, 6, 8, 15, 30, DateTimeKind.Utc);
        var rawBytes = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var tsEpoch = 1765000000;

        var doc = new BsonDocument
        {
            { "Id", oid },
            { "IntVal", 42 },
            { "LongVal", 9_000_000_000L },
            { "ShortVal", 32000 },
            { "ByteVal", 250 },
            { "SByteVal", -120 },
            { "DoubleVal", 123.456 },
            { "FloatVal", 12.5 },
            { "DecimalVal", new BsonDecimal128(99999.1234m) },
            { "BoolVal", true },
            { "StringVal", "MongoDB-UDAL" },
            { "GuidVal", new BsonBinaryData(guid, GuidRepresentation.Standard) },
            { "BinaryVal", new BsonBinaryData(rawBytes, BsonBinarySubType.Binary) },
            { "DateTimeVal", new BsonDateTime(utcNow) },
            { "TimestampVal", new BsonTimestamp(tsEpoch, 1) },
            { "DateOnlyVal", "2026-12-06" },
            { "TimeOnlyVal", "14:45:00" },
            { "TimeSpanVal", "02:30:15" },
            { "Status", (int)EMongoTestStatus.Active },
            { "NullableInt", BsonNull.Value },
            { "NullableGuid", BsonUndefined.Value },
            { "NullableString", BsonNull.Value },
            { "StringArray", new BsonArray { "alpha", "beta", "gamma" } },
            { "IntArray", new BsonArray { 10, 20, 30 } },
            { "StringList", new BsonArray { "one", "two" } },
            { "IntSet", new BsonArray { 1, 2, 2, 3 } },
            { "JsonProfile", "{\"Nickname\":\"Neo\",\"Level\":99,\"Badges\":[\"mvp\",\"core\"]}" }
        };

        var wrapper = new MongoResultSetWrapper([doc]);
        Assert.True(wrapper.Status);
        Assert.Single(wrapper.Rows);

        var mapped = wrapper.ToFirstOrDefault<MongoAllTypesModel>();
        Assert.NotNull(mapped);
        Assert.Equal(oid.ToString(), mapped!.Id);
        Assert.Equal(42, mapped.IntVal);
        Assert.Equal(9_000_000_000L, mapped.LongVal);
        Assert.Equal((short)32000, mapped.ShortVal);
        Assert.Equal((byte)250, mapped.ByteVal);
        Assert.Equal((sbyte)-120, mapped.SByteVal);
        Assert.Equal(123.456, mapped.DoubleVal, 5);
        Assert.Equal(12.5f, mapped.FloatVal, 3);
        Assert.Equal(99999.1234m, mapped.DecimalVal);
        Assert.True(mapped.BoolVal);
        Assert.Equal("MongoDB-UDAL", mapped.StringVal);
        Assert.Equal(guid, mapped.GuidVal);
        Assert.Equal(rawBytes, mapped.BinaryVal);
        Assert.Equal(utcNow, mapped.DateTimeVal);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(tsEpoch), mapped.TimestampVal);
        Assert.Equal(new DateOnly(2026, 12, 6), mapped.DateOnlyVal);
        Assert.Equal(new TimeOnly(14, 45, 0), mapped.TimeOnlyVal);
        Assert.Equal(new TimeSpan(2, 30, 15), mapped.TimeSpanVal);
        Assert.Equal(EMongoTestStatus.Active, mapped.Status);
        Assert.Null(mapped.NullableInt);
        Assert.Null(mapped.NullableGuid);
        Assert.Null(mapped.NullableString);
        Assert.Equal(["alpha", "beta", "gamma"], mapped.StringArray);
        Assert.Equal([10, 20, 30], mapped.IntArray);
        Assert.Equal(["one", "two"], mapped.StringList);
        Assert.Equal(new HashSet<int> { 1, 2, 3 }, mapped.IntSet);
        Assert.NotNull(mapped.JsonProfile);
        Assert.Equal("Neo", mapped.JsonProfile!.Nickname);
        Assert.Equal(99, mapped.JsonProfile.Level);
        Assert.Equal(["mvp", "core"], mapped.JsonProfile.Badges);
    }

    [Fact]
    public void MongoResultSetWrapper_MultiRow_BsonNullInFirstRow_NestedDocuments_And_Columns()
    {
        var docs = new List<BsonDocument>
        {
            new()
            {
                { "Id", 1 },
                { "Name", BsonNull.Value },
                { "Amount", new BsonDecimal128(10.5m) },
                { "IsActive", true },
                { "CreatedAt", new BsonDateTime(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)) },
                { "Profile", new BsonDocument { { "Nickname", "First" }, { "Level", 1 } } },
                { "Items", new BsonArray { new BsonDocument { { "Nickname", "Sub1" }, { "Level", 10 } } } }
            },
            new()
            {
                { "Id", 2 },
                { "Name", "SecondRow" },
                { "Amount", new BsonDecimal128(20.75m) },
                { "IsActive", false },
                { "CreatedAt", new BsonDateTime(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)) },
                { "Profile", BsonNull.Value }
            }
        };

        var wrapper = new MongoResultSetWrapper(docs);
        Assert.True(wrapper.Status);
        Assert.Equal(2, wrapper.Rows.Count);

        // Verify ToList / ToArray / ToRange
        var list = wrapper.ToList<MongoBenchModel>();
        Assert.NotNull(list);
        Assert.Equal(2, list!.Count);
        Assert.Equal(1, list[0].Id);
        Assert.Null(list[0].Name);
        Assert.Equal(10.5m, list[0].Amount);
        Assert.Equal(2, list[1].Id);
        Assert.Equal("SecondRow", list[1].Name);
        Assert.Equal(20.75m, list[1].Amount);

        var range = wrapper.ToRange<MongoBenchModel>(1, 1);
        Assert.NotNull(range);
        Assert.Single(range!);
        Assert.Equal("SecondRow", range![0].Name);

        // Verify nested BsonDocument & BsonArray of documents
        var profileCell = wrapper.Rows[0].GetRowWrapper()["Profile"];
        var nestedProfile = Assert.IsType<MongoResultSetWrapper>(profileCell.ValueAsObject);
        var mappedProfile = nestedProfile.ToFirstOrDefault<MongoNestedProfileDto>();
        Assert.Equal("First", mappedProfile!.Nickname);
        Assert.Equal(1, mappedProfile.Level);

        var itemsCell = wrapper.Rows[0].GetRowWrapper()["Items"];
        var nestedItems = Assert.IsType<MongoResultSetWrapper>(itemsCell.ValueAsObject);
        var mappedItems = nestedItems.ToList<MongoNestedProfileDto>();
        Assert.Single(mappedItems!);
        Assert.Equal("Sub1", mappedItems![0].Nickname);

        // Verify ColumnCollection bounds safety
        var byIndexes = wrapper.Columns.GetColumnWrapperByIndexes([-1, 0, 999]);
        Assert.Single(byIndexes);
        Assert.True(byIndexes.ContainsKey(0));

        var byNames = wrapper.Columns.GetColumnWrapperByColumnNames(["Id", "Name", "NonExistent"]);
        Assert.Equal(2, byNames.Count);
        Assert.Equal(2, wrapper.Columns["Name"].GetColumnWrapper().Count);
    }

    [Fact]
    public void MongoResultSetWrapper_DynamicILEmit_10000Iterations_Performance_And_ZeroGCGen2()
    {
        var doc = new BsonDocument
        {
            { "Id", 101 },
            { "Name", "PerfTest" },
            { "Amount", new BsonDecimal128(499.99m) },
            { "IsActive", true },
            { "CreatedAt", new BsonDateTime(new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc)) }
        };
        var wrapper = new MongoResultSetWrapper([doc]);

        // Warmup IL Emit delegate cache
        var warmup = wrapper.ToFirstOrDefault<MongoBenchModel>();
        Assert.NotNull(warmup);
        Assert.Equal(101, warmup!.Id);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen2Before = GC.CollectionCount(2);
        var sw = Stopwatch.StartNew();

        const int iterations = 10_000;
        for (int i = 0; i < iterations; i++)
        {
            var obj = wrapper.ToFirstOrDefault<MongoBenchModel>();
            if (obj == null || obj.Id != 101) throw new InvalidOperationException("Mapping mismatch");
        }

        sw.Stop();
        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = iterations / sw.Elapsed.TotalSeconds;

        _output.WriteLine($"MongoDB IL Emit 10k iterations: {sw.ElapsedMilliseconds}ms ({opsPerSec:N0} ops/s), Gen2 delta: {gen2Delta}");
        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 10_000, $"Expected > 10,000 ops/s, got {opsPerSec:N0}");
    }
}
