using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.NpOn.RedisExtCm.Results;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public enum ERedisTestRole
{
    None = 0,
    Viewer = 1,
    Editor = 2,
    Admin = 3
}

public class RedisProfileDto
{
    public string DisplayName { get; set; } = string.Empty;
    public int Score { get; set; }
    public List<string> Roles { get; set; } = new();
}

public class RedisHashAllTypesModel
{
    public int Id { get; set; }
    public long BigId { get; set; }
    public short SmallVal { get; set; }
    public byte ByteVal { get; set; }
    public sbyte SByteVal { get; set; }
    public float FloatVal { get; set; }
    public double DoubleVal { get; set; }
    public decimal DecimalVal { get; set; }
    public bool IsActive { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid CorrelationId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateOnly BirthDate { get; set; }
    public TimeOnly AlarmTime { get; set; }
    public TimeSpan SessionTtl { get; set; }
    public int RoleCode { get; set; }
    public int? NullableInt { get; set; }
    public Guid? NullableGuid { get; set; }
    public string[] Tags { get; set; } = [];
    public List<int> Scores { get; set; } = new();
    public Dictionary<string, int> Counters { get; set; } = new();
    public RedisProfileDto? Profile { get; set; }
}

public class RedisBenchModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public decimal Balance { get; set; }
}

[Collection("DriverGcBenchmarks")]
public class RedisDriverExhaustiveTests
{
    private readonly ITestOutputHelper _output;

    public RedisDriverExhaustiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void RedisUtils_As_ShouldConvertAllPrimitiveAndSpecialTypes()
    {
        var guid = Guid.NewGuid();
        var utcDt = new DateTime(2026, 12, 6, 10, 20, 30, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 10, 20, 30, TimeSpan.FromHours(7));
        var dateOnly = new DateOnly(2026, 12, 6);
        var timeOnly = new TimeOnly(14, 30, 45);
        var timeSpan = new TimeSpan(1, 2, 3, 4);
        var bytes = new byte[] { 10, 20, 30, 40 };

        Assert.Equal("hello", ((RedisValue)"hello").As<string>());
        Assert.Equal('Z', ((RedisValue)"Z").As<char>());
        Assert.True(((RedisValue)"true").As<bool>());
        Assert.False(((RedisValue)"false").As<bool>());
        Assert.True(((RedisValue)"1").As<bool>());
        Assert.False(((RedisValue)"0").As<bool>());

        Assert.Equal((byte)255, ((RedisValue)"255").As<byte>());
        Assert.Equal((sbyte)-128, ((RedisValue)"-128").As<sbyte>());
        Assert.Equal((short)-32000, ((RedisValue)"-32000").As<short>());
        Assert.Equal((ushort)65000, ((RedisValue)"65000").As<ushort>());
        Assert.Equal(42, ((RedisValue)42).As<int>());
        Assert.Equal(4000000000u, ((RedisValue)"4000000000").As<uint>());
        Assert.Equal(9000000000000L, ((RedisValue)9000000000000L).As<long>());
        Assert.Equal(18000000000000000000UL, ((RedisValue)"18000000000000000000").As<ulong>());
        Assert.Equal(3.5f, ((RedisValue)"3.5").As<float>(), 3);
        Assert.Equal(123.456789, ((RedisValue)123.456789).As<double>(), 6);
        Assert.Equal(98765.4321m, ((RedisValue)"98765.4321").As<decimal>());
        Assert.Equal(bytes, ((RedisValue)bytes).As<byte[]>());

        // Guid (string and 16-byte binary)
        Assert.Equal(guid, ((RedisValue)guid.ToString()).As<Guid>());
        Assert.Equal(guid, ((RedisValue)guid.ToByteArray()).As<Guid>());

        // Temporal types
        Assert.Equal(utcDt, ((RedisValue)utcDt.ToString("O")).As<DateTime>());
        Assert.Equal(dto, ((RedisValue)dto.ToString("O")).As<DateTimeOffset>());
        Assert.Equal(dateOnly, ((RedisValue)"2026-12-06").As<DateOnly>());
        Assert.Equal(timeOnly, ((RedisValue)"14:30:45").As<TimeOnly>());
        Assert.Equal(timeSpan, ((RedisValue)timeSpan.ToString("c")).As<TimeSpan>());

        // Enums (name case-insensitive and integer)
        Assert.Equal(ERedisTestRole.Admin, ((RedisValue)"admin").As<ERedisTestRole>());
        Assert.Equal(ERedisTestRole.Editor, ((RedisValue)"2").As<ERedisTestRole>());
    }

    [Fact]
    public void RedisUtils_As_ShouldHandleNullablesAndComplexJsonTypes()
    {
        var guid = Guid.NewGuid();

        Assert.Null(RedisValue.Null.As<int?>());
        Assert.Null(RedisValue.Null.As<Guid?>());
        Assert.Null(RedisValue.Null.As<DateTime?>());
        Assert.Null(RedisValue.Null.As<ERedisTestRole?>());
        Assert.Null(RedisValue.Null.As<string>());
        Assert.Null(RedisValue.Null.As<RedisProfileDto>());

        Assert.Equal(99, ((RedisValue)"99").As<int?>());
        Assert.Equal(guid, ((RedisValue)guid.ToString()).As<Guid?>());
        Assert.Equal(ERedisTestRole.Viewer, ((RedisValue)"Viewer").As<ERedisTestRole?>());

        var profile = new RedisProfileDto { DisplayName = "Alice", Score = 500, Roles = ["admin", "ops"] };
        var json = JsonSerializer.Serialize(profile);
        var deserialized = ((RedisValue)json).As<RedisProfileDto>();
        Assert.NotNull(deserialized);
        Assert.Equal("Alice", deserialized!.DisplayName);
        Assert.Equal(500, deserialized.Score);
        Assert.Equal(["admin", "ops"], deserialized.Roles);

        var arr = ((RedisValue)"[\"x\",\"y\",\"z\"]").As<string[]>();
        Assert.Equal(["x", "y", "z"], arr);

        var dict = ((RedisValue)"{\"a\":1,\"b\":2}").As<Dictionary<string, int>>();
        Assert.Equal(1, dict!["a"]);
        Assert.Equal(2, dict["b"]);
    }

    [Fact]
    public void RedisValueWrapper_SingleMultiAndNull_ShouldConvertSafely()
    {
        var nullWrapper = new RedisValueWrapper(new RedisValueContainer(RedisValue.Null));
        Assert.False(nullWrapper.Status);
        Assert.Null(nullWrapper.As<int?>());
        Assert.Null(nullWrapper.GetRowWrapper()["value"].ValueAsObject);
        Assert.Empty(nullWrapper.RowWrappers);

        var singleWrapper = new RedisValueWrapper(new RedisValueContainer("12345.67"));
        Assert.True(singleWrapper.Status);
        Assert.Equal(12345.67m, singleWrapper.As<decimal>());
        Assert.Equal("12345.67", singleWrapper.As<string>());
        Assert.Single(singleWrapper.RowWrappers);

        var singleGuid = Guid.NewGuid();
        var guidWrapper = new RedisValueWrapper(new RedisValueContainer(singleGuid.ToString()));
        Assert.Equal(singleGuid, guidWrapper.As<Guid>());
        Assert.Equal([singleGuid], guidWrapper.AsArray<Guid>());

        var multiWrapper = new RedisValueWrapper(new RedisValueContainer(new RedisValue[] { "10", RedisValue.Null, "30" }));
        Assert.True(multiWrapper.Status);
        Assert.Equal(10, multiWrapper.As<int>());
        var arr = multiWrapper.AsArray<int?>();
        Assert.Equal(new int?[] { 10, null, 30 }, arr);
        Assert.Equal(3, multiWrapper.RowWrappers.Count);
    }

    [Fact]
    public void RedisHashWrapper_AllTypes_NullSafety_And_DynamicILEmit_ToObject()
    {
        var emptyHash = new RedisHashWrapper(null);
        Assert.False(emptyHash.Status);

        var guid = Guid.NewGuid();
        var utcDt = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

        var entries = new HashEntry[]
        {
            new("Id", "77"),
            new("BigId", "9876543210123"),
            new("SmallVal", "1234"),
            new("ByteVal", "200"),
            new("SByteVal", "-50"),
            new("FloatVal", "2.5"),
            new("DoubleVal", "99.125"),
            new("DecimalVal", "123456.789"),
            new("IsActive", "true"),
            new("Name", "RedisUser"),
            new("CorrelationId", guid.ToString()),
            new("CreatedAt", utcDt.ToString("O")),
            new("UpdatedAt", dto.ToString("O")),
            new("BirthDate", "2000-05-15"),
            new("AlarmTime", "07:30:00"),
            new("SessionTtl", "00:45:00"),
            new("RoleCode", ((int)ERedisTestRole.Admin).ToString()),
            new("NullableInt", RedisValue.Null),
            new("NullableGuid", RedisValue.Null),
            new("Tags", "[\"cache\",\"fast\"]"),
            new("Scores", "[10,20,30]"),
            new("Counters", "{\"hits\":5,\"misses\":1}"),
            new("Profile", "{\"DisplayName\":\"Bob\",\"Score\":88,\"Roles\":[\"editor\"]}")
        };

        var hashWrapper = new RedisHashWrapper(entries);
        Assert.True(hashWrapper.Status);
        Assert.Single(hashWrapper.RowWrappers);

        var fieldCollection = Assert.IsType<RedisHashFieldCollection>(hashWrapper.CollectionWrappers);
        Assert.Equal(entries.Length, fieldCollection.Count);
        Assert.Null(fieldCollection["NullableInt"].ValueAsObject);

        var mapped = hashWrapper.ToFirstOrDefault<RedisHashAllTypesModel>();
        Assert.NotNull(mapped);
        Assert.Equal(77, mapped!.Id);
        Assert.Equal(9876543210123L, mapped.BigId);
        Assert.Equal((short)1234, mapped.SmallVal);
        Assert.Equal((byte)200, mapped.ByteVal);
        Assert.Equal((sbyte)-50, mapped.SByteVal);
        Assert.Equal(2.5f, mapped.FloatVal, 3);
        Assert.Equal(99.125, mapped.DoubleVal, 5);
        Assert.Equal(123456.789m, mapped.DecimalVal);
        Assert.True(mapped.IsActive);
        Assert.Equal("RedisUser", mapped.Name);
        Assert.Equal(guid, mapped.CorrelationId);
        Assert.Equal(utcDt, mapped.CreatedAt.ToUniversalTime());
        Assert.Equal(dto, mapped.UpdatedAt);
        Assert.Equal(new DateOnly(2000, 5, 15), mapped.BirthDate);
        Assert.Equal(new TimeOnly(7, 30, 0), mapped.AlarmTime);
        Assert.Equal(TimeSpan.FromMinutes(45), mapped.SessionTtl);
        Assert.Equal((int)ERedisTestRole.Admin, mapped.RoleCode);
        Assert.Null(mapped.NullableInt);
        Assert.Null(mapped.NullableGuid);
        Assert.Equal(["cache", "fast"], mapped.Tags);
        Assert.Equal([10, 20, 30], mapped.Scores);
        Assert.Equal(5, mapped.Counters["hits"]);
        Assert.NotNull(mapped.Profile);
        Assert.Equal("Bob", mapped.Profile!.DisplayName);
        Assert.Equal(88, mapped.Profile.Score);
    }

    [Fact]
    public void RedisHashWrapper_DynamicILEmit_10000Iterations_Performance_And_ZeroGCGen2()
    {
        var entries = new HashEntry[]
        {
            new("Id", "42"),
            new("Name", "FastHash"),
            new("IsActive", "true"),
            new("Balance", "999.95")
        };
        var hashWrapper = new RedisHashWrapper(entries);

        var warmup = hashWrapper.ToFirstOrDefault<RedisBenchModel>();
        Assert.NotNull(warmup);
        Assert.Equal(42, warmup!.Id);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen2Before = GC.CollectionCount(2);
        var sw = Stopwatch.StartNew();

        const int iterations = 10_000;
        for (int i = 0; i < iterations; i++)
        {
            var obj = hashWrapper.ToFirstOrDefault<RedisBenchModel>();
            if (obj == null || obj.Id != 42) throw new InvalidOperationException("Mapping mismatch");
        }

        sw.Stop();
        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = iterations / sw.Elapsed.TotalSeconds;

        _output.WriteLine($"Redis Hash IL Emit 10k iterations: {sw.ElapsedMilliseconds}ms ({opsPerSec:N0} ops/s), Gen2 delta: {gen2Delta}");
        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 10_000, $"Expected > 10,000 ops/s, got {opsPerSec:N0}");
    }
}
