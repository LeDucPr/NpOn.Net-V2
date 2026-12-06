using System.Diagnostics;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Results;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public enum EElasticTestCategory
{
    General = 0,
    Medical = 1,
    Telemetry = 2
}

public class ElasticNestedMetadataDto
{
    public string Source { get; set; } = string.Empty;
    public int Priority { get; set; }
    public List<string> Labels { get; set; } = new();
}

public class ElasticAllTypesModel
{
    public int Id { get; set; }
    public long Sequence { get; set; }
    public short ShortCode { get; set; }
    public byte FlagByte { get; set; }
    public float FloatVal { get; set; }
    public double DoubleVal { get; set; }
    public decimal DecimalVal { get; set; }
    public bool IsIndexed { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid TraceId { get; set; }
    public DateTime IndexedAt { get; set; }
    public DateTimeOffset EventTime { get; set; }
    public DateOnly PartitionDate { get; set; }
    public TimeOnly WindowTime { get; set; }
    public TimeSpan Latency { get; set; }
    public EElasticTestCategory Category { get; set; }
    public int? NullableInt { get; set; }
    public Guid? NullableGuid { get; set; }
    public string? NullableNote { get; set; }
    public string[] Keywords { get; set; } = [];
    public int[] Buckets { get; set; } = [];
    public List<string> Tags { get; set; } = new();
    public Dictionary<string, int> Facets { get; set; } = new();
    public ElasticNestedMetadataDto? Metadata { get; set; }
}

public class ElasticBenchModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public double Score { get; set; }
    public bool IsActive { get; set; }
}

[Collection("DriverGcBenchmarks")]
public class ElasticSearchDriverExhaustiveTests
{
    private readonly ITestOutputHelper _output;

    public ElasticSearchDriverExhaustiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void ElasticSearchValueWrapper_ToModel_And_ToModels_ShouldHandleJsonRawDataAndNullSafety()
    {
        // Null / failed container safety
        var nullWrapper = new ElasticSearchValueWrapper(null);
        Assert.False(nullWrapper.Status);
        Assert.Null(nullWrapper.ToModel<ElasticBenchModel>());
        Assert.Null(nullWrapper.ToModels<ElasticBenchModel>());

        var failedWrapper = new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false, "{\"Id\":1}"));
        Assert.False(failedWrapper.Status);
        Assert.Null(failedWrapper.ToModel<ElasticBenchModel>());

        // Full model via RawJson with metadata
        var guid = Guid.NewGuid();
        var docObj = new
        {
            id = 10,
            sequence = 9876543210L,
            shortCode = 123,
            flagByte = 255,
            floatVal = 4.5f,
            doubleVal = 98.765,
            decimalVal = 12345.67m,
            isIndexed = true,
            title = "ES Document",
            traceId = guid,
            indexedAt = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc),
            eventTime = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.FromHours(7)),
            partitionDate = new DateOnly(2026, 12, 6),
            windowTime = new TimeOnly(8, 30, 0),
            latency = TimeSpan.FromMilliseconds(250),
            category = "Telemetry",
            nullableInt = (int?)null,
            nullableGuid = (Guid?)null,
            nullableNote = (string?)null,
            keywords = new[] { "search", "aiot" },
            buckets = new[] { 1, 2, 3 },
            tags = new List<string> { "v2", "prod" },
            facets = new Dictionary<string, int> { ["ok"] = 100, ["err"] = 2 },
            metadata = new { source = "gateway", priority = 5, labels = new[] { "hot", "edge" } }
        };

        var json = JsonSerializer.Serialize(docObj);
        var container = new ElasticSearchValueContainer(true, json, docObj)
        {
            Took = 12,
            Shards = new ElasticSearchValueShardStatistics { Total = 5, Successful = 5, Failed = 0, Skipped = 0 }
        };
        var wrapper = new ElasticSearchValueWrapper(container);
        Assert.True(wrapper.Status);
        Assert.Equal(12, wrapper.Parent.Took);
        Assert.Equal(5, wrapper.Parent.Shards!.Successful);
        Assert.Same(docObj, wrapper.GetRawData());

        var model = wrapper.ToModel<ElasticAllTypesModel>();
        Assert.NotNull(model);
        Assert.Equal(10, model!.Id);
        Assert.Equal(9876543210L, model.Sequence);
        Assert.Equal((short)123, model.ShortCode);
        Assert.Equal((byte)255, model.FlagByte);
        Assert.Equal(4.5f, model.FloatVal, 3);
        Assert.Equal(98.765, model.DoubleVal, 5);
        Assert.Equal(12345.67m, model.DecimalVal);
        Assert.True(model.IsIndexed);
        Assert.Equal("ES Document", model.Title);
        Assert.Equal(guid, model.TraceId);
        Assert.Equal(new DateOnly(2026, 12, 6), model.PartitionDate);
        Assert.Equal(new TimeOnly(8, 30, 0), model.WindowTime);
        Assert.Equal(TimeSpan.FromMilliseconds(250), model.Latency);
        Assert.Equal(EElasticTestCategory.Telemetry, model.Category);
        Assert.Null(model.NullableInt);
        Assert.Null(model.NullableGuid);
        Assert.Null(model.NullableNote);
        Assert.Equal(["search", "aiot"], model.Keywords);
        Assert.Equal([1, 2, 3], model.Buckets);
        Assert.Equal(["v2", "prod"], model.Tags);
        Assert.Equal(100, model.Facets["ok"]);
        Assert.NotNull(model.Metadata);
        Assert.Equal("gateway", model.Metadata!.Source);
        Assert.Equal(5, model.Metadata.Priority);

        // Fallback to RawData when RawJson is null (JsonElement & typed list)
        using var jsonDoc = JsonDocument.Parse("{\"Id\":7,\"Title\":\"FromRawDoc\",\"Score\":9.5,\"IsActive\":true}");
        var fromRawDoc = new ElasticSearchValueWrapper(new ElasticSearchValueContainer(true, null, jsonDoc));
        var rawModel = fromRawDoc.ToModel<ElasticBenchModel>();
        Assert.NotNull(rawModel);
        Assert.Equal(7, rawModel!.Id);
        Assert.Equal("FromRawDoc", rawModel.Title);

        // ToModels from JSON array
        var listJson = "[{\"Id\":1,\"Title\":\"A\",\"Score\":1.1,\"IsActive\":true},{\"Id\":2,\"Title\":\"B\",\"Score\":2.2,\"IsActive\":false}]";
        var listWrapper = new ElasticSearchValueWrapper(new ElasticSearchValueContainer(true, listJson));
        var models = listWrapper.ToModels<ElasticBenchModel>()?.ToList();
        Assert.NotNull(models);
        Assert.Equal(2, models!.Count);
        Assert.Equal("B", models[1].Title);
    }

    [Fact]
    public void ElasticSearchWrapperResult_As_And_AsArray_ShouldConvertAllTypes()
    {
        var nullResult = new ElasticSearchWrapperResult(null);
        Assert.False(nullResult.Status);
        Assert.Null(nullResult.As<int?>());
        Assert.Empty(nullResult.RowWrappers);

        var guid = Guid.NewGuid();
        Assert.Equal(42, new ElasticSearchWrapperResult(new ElasticSearchContainer("42")).As<int>());
        Assert.Equal(42, new ElasticSearchWrapperResult(new ElasticSearchContainer(42L)).As<int?>());
        Assert.Equal(guid, new ElasticSearchWrapperResult(new ElasticSearchContainer(guid.ToString())).As<Guid>());
        Assert.Equal(guid, new ElasticSearchWrapperResult(new ElasticSearchContainer(guid.ToString())).As<Guid?>());
        Assert.Equal(new DateOnly(2026, 12, 6), new ElasticSearchWrapperResult(new ElasticSearchContainer("2026-12-06")).As<DateOnly>());
        Assert.Equal(new TimeOnly(14, 30, 0), new ElasticSearchWrapperResult(new ElasticSearchContainer("14:30:00")).As<TimeOnly>());
        Assert.Equal(TimeSpan.FromMinutes(15), new ElasticSearchWrapperResult(new ElasticSearchContainer("00:15:00")).As<TimeSpan>());
        Assert.Equal(EElasticTestCategory.Medical, new ElasticSearchWrapperResult(new ElasticSearchContainer("Medical")).As<EElasticTestCategory>());

        var rawBytes = new byte[] { 1, 2, 3, 4 };
        var b64 = Convert.ToBase64String(rawBytes);
        Assert.Equal(rawBytes, new ElasticSearchWrapperResult(new ElasticSearchContainer(b64)).As<byte[]>());

        // JsonElement -> complex object
        using var jDoc = JsonDocument.Parse("{\"Source\":\"es\",\"Priority\":3,\"Labels\":[\"a\"]}");
        var elemWrapper = new ElasticSearchWrapperResult(new ElasticSearchContainer(jDoc.RootElement));
        var meta = elemWrapper.As<ElasticNestedMetadataDto>();
        Assert.NotNull(meta);
        Assert.Equal("es", meta!.Source);
        Assert.Equal(3, meta.Priority);

        // Multi-value AsArray with mixed types & null
        var multi = new ElasticSearchWrapperResult(new ElasticSearchContainer(new object[] { "10", "20", 30L }));
        Assert.Equal([10, 20, 30], multi.AsArray<int>());
    }

    [Fact]
    public void ElasticSearchWrapperResult_JsonAndDict_DynamicILEmit_ToObject_ShouldMapAllTypes()
    {
        var guid = Guid.NewGuid();
        var json1 = JsonSerializer.Serialize(new
        {
            Id = 101,
            Sequence = 5555555555L,
            ShortCode = 12,
            FlagByte = 7,
            FloatVal = 1.5,
            DoubleVal = 22.75,
            DecimalVal = 999.99,
            IsIndexed = true,
            Title = "Doc One",
            TraceId = guid.ToString(),
            IndexedAt = "2026-12-06T10:00:00Z",
            EventTime = "2026-12-06T10:00:00+07:00",
            PartitionDate = "2026-12-06",
            WindowTime = "09:15:00",
            Latency = "00:00:05",
            Category = (int)EElasticTestCategory.Medical,
            NullableInt = (int?)null,
            NullableGuid = (Guid?)null,
            NullableNote = (string?)null,
            Keywords = new[] { "k1", "k2" },
            Buckets = new[] { 10, 20 },
            Tags = new[] { "t1", "t2" },
            Facets = new Dictionary<string, int> { ["x"] = 9 },
            Metadata = new { Source = "node1", Priority = 1, Labels = new[] { "l1" } }
        });

        var singleWrapper = new ElasticSearchWrapperResult(new ElasticSearchContainer(json1));
        Assert.True(singleWrapper.Status);
        Assert.Single(singleWrapper.RowWrappers);

        var mapped = singleWrapper.ToFirstOrDefault<ElasticAllTypesModel>();
        Assert.NotNull(mapped);
        Assert.Equal(101, mapped!.Id);
        Assert.Equal(5555555555L, mapped.Sequence);
        Assert.Equal((short)12, mapped.ShortCode);
        Assert.Equal((byte)7, mapped.FlagByte);
        Assert.Equal(1.5f, mapped.FloatVal, 3);
        Assert.Equal(22.75, mapped.DoubleVal, 5);
        Assert.Equal(999.99m, mapped.DecimalVal);
        Assert.True(mapped.IsIndexed);
        Assert.Equal("Doc One", mapped.Title);
        Assert.Equal(guid, mapped.TraceId);
        Assert.Equal(new DateOnly(2026, 12, 6), mapped.PartitionDate);
        Assert.Equal(new TimeOnly(9, 15, 0), mapped.WindowTime);
        Assert.Equal(TimeSpan.FromSeconds(5), mapped.Latency);
        Assert.Equal(EElasticTestCategory.Medical, mapped.Category);
        Assert.Null(mapped.NullableInt);
        Assert.Null(mapped.NullableGuid);
        Assert.Null(mapped.NullableNote);
        Assert.Equal(["k1", "k2"], mapped.Keywords);
        Assert.Equal([10, 20], mapped.Buckets);
        Assert.Equal(["t1", "t2"], mapped.Tags);
        Assert.Equal(9, mapped.Facets["x"]);
        Assert.NotNull(mapped.Metadata);
        Assert.Equal("node1", mapped.Metadata!.Source);

        // Multi-document via Dictionaries
        var dict1 = new Dictionary<string, object?> { ["Id"] = 1, ["Title"] = "First", ["Score"] = 9.1, ["IsActive"] = true };
        var dict2 = new Dictionary<string, object?> { ["Id"] = 2, ["Title"] = "Second", ["Score"] = 8.2, ["IsActive"] = false };
        var multiWrapper = new ElasticSearchWrapperResult(new ElasticSearchContainer(new object[] { dict1, dict2 }));
        var list = multiWrapper.ToList<ElasticBenchModel>();
        Assert.NotNull(list);
        Assert.Equal(2, list!.Count);
        Assert.Equal("First", list[0].Title);
        Assert.Equal("Second", list[1].Title);
    }

    [Fact]
    public void ElasticSearchWrapperResult_DynamicILEmit_10000Iterations_Performance_And_ZeroGCGen2()
    {
        var dict = new Dictionary<string, object?>
        {
            ["Id"] = 500,
            ["Title"] = "PerfDoc",
            ["Score"] = 99.5,
            ["IsActive"] = true
        };
        var wrapper = new ElasticSearchWrapperResult(new ElasticSearchContainer(dict));

        var warmup = wrapper.ToFirstOrDefault<ElasticBenchModel>();
        Assert.NotNull(warmup);
        Assert.Equal(500, warmup!.Id);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen2Before = GC.CollectionCount(2);
        var sw = Stopwatch.StartNew();

        const int iterations = 10_000;
        for (int i = 0; i < iterations; i++)
        {
            var obj = wrapper.ToFirstOrDefault<ElasticBenchModel>();
            if (obj == null || obj.Id != 500) throw new InvalidOperationException("Mapping mismatch");
        }

        sw.Stop();
        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = iterations / sw.Elapsed.TotalSeconds;

        _output.WriteLine($"ElasticSearch IL Emit 10k iterations: {sw.ElapsedMilliseconds}ms ({opsPerSec:N0} ops/s), Gen2 delta: {gen2Delta}");
        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 10_000, $"Expected > 10,000 ops/s, got {opsPerSec:N0}");
    }
}
