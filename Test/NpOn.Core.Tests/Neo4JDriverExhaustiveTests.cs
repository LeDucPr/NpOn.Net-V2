using System.Data;
using System.Diagnostics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.NpOn.Neo4JExtCm.Results;
using Neo4j.Driver;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

public enum ENeo4JTestRelationKind
{
    Unknown = 0,
    Friend = 1,
    Colleague = 2
}

public class Neo4JComplexParamDto
{
    public string Name { get; set; } = string.Empty;
    public Guid ExternalId { get; set; }
    public DateOnly JoinDate { get; set; }
    public ENeo4JTestRelationKind Kind { get; set; }
    public List<string> Tags { get; set; } = new();
}

public class Neo4JAllTypesModel
{
    public int IntVal { get; set; }
    public long LongVal { get; set; }
    public short ShortVal { get; set; }
    public byte ByteVal { get; set; }
    public float FloatVal { get; set; }
    public double DoubleVal { get; set; }
    public decimal DecimalVal { get; set; }
    public bool BoolVal { get; set; }
    public string StringVal { get; set; } = string.Empty;
    public Guid GuidVal { get; set; }
    public byte[] BytesVal { get; set; } = [];
    public DateTime LocalDateTimeVal { get; set; }
    public DateTimeOffset ZonedDateTimeVal { get; set; }
    public DateOnly LocalDateVal { get; set; }
    public TimeOnly LocalTimeVal { get; set; }
    public TimeOnly OffsetTimeVal { get; set; }
    public TimeSpan DurationVal { get; set; }
    public ENeo4JTestRelationKind Kind { get; set; }
    public int? NullableInt { get; set; }
    public string? NullableString { get; set; }
    public List<string> StringList { get; set; } = new();
    public HashSet<int> IntSet { get; set; } = new();
    public Dictionary<string, object?> PointMap { get; set; } = new();
    public Dictionary<string, object?> NodeMap { get; set; } = new();
    public Dictionary<string, object?> RelMap { get; set; } = new();
    public Dictionary<string, object?> PathMap { get; set; } = new();
}

public class Neo4JBenchModel
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public double Weight { get; set; }
    public bool Active { get; set; }
}

#region In-Memory Neo4j.Driver Test Doubles

internal sealed class FakeNeo4JNode : INode
{
    public FakeNeo4JNode(string elementId, IReadOnlyList<string> labels, IReadOnlyDictionary<string, object> properties)
    {
        ElementId = elementId;
        Labels = labels;
        Properties = properties;
    }

    public object this[string key] => Properties[key];
    public IReadOnlyDictionary<string, object> Properties { get; }
    [Obsolete]
    public long Id => 1;
    public string ElementId { get; }
    public IReadOnlyList<string> Labels { get; }
    public T Get<T>(string key) => (T)Properties[key];
    public bool TryGet<T>(string key, out T value)
    {
        if (Properties.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }
        value = default!;
        return false;
    }
    public bool Equals(INode? other) => other != null && other.ElementId == ElementId;
}

internal sealed class FakeNeo4JRelationship : IRelationship
{
    public FakeNeo4JRelationship(
        string elementId,
        string type,
        string startNodeElementId,
        string endNodeElementId,
        IReadOnlyDictionary<string, object> properties)
    {
        ElementId = elementId;
        Type = type;
        StartNodeElementId = startNodeElementId;
        EndNodeElementId = endNodeElementId;
        Properties = properties;
    }

    public object this[string key] => Properties[key];
    public IReadOnlyDictionary<string, object> Properties { get; }
    [Obsolete]
    public long Id => 10;
    public string ElementId { get; }
    public string Type { get; }
    [Obsolete]
    public long StartNodeId => 1;
    public string StartNodeElementId { get; }
    [Obsolete]
    public long EndNodeId => 2;
    public string EndNodeElementId { get; }
    public T Get<T>(string key) => (T)Properties[key];
    public bool TryGet<T>(string key, out T value)
    {
        if (Properties.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }
        value = default!;
        return false;
    }
    public bool Equals(IRelationship? other) => other != null && other.ElementId == ElementId;
}

internal sealed class FakeNeo4JPath : IPath
{
    public FakeNeo4JPath(IReadOnlyList<INode> nodes, IReadOnlyList<IRelationship> relationships)
    {
        Nodes = nodes;
        Relationships = relationships;
    }

    public INode Start => Nodes[0];
    public INode End => Nodes[^1];
    public IReadOnlyList<INode> Nodes { get; }
    public IReadOnlyList<IRelationship> Relationships { get; }
    public bool Equals(IPath? other) => ReferenceEquals(this, other);
}

internal sealed class FakeNeo4JRecord : IRecord
{
    private readonly Dictionary<string, object> _values;
    private readonly List<string> _keys;

    public FakeNeo4JRecord(Dictionary<string, object> values)
    {
        _values = values;
        _keys = values.Keys.ToList();
    }

    public object this[int index] => _values[_keys[index]];
    public object this[string key] => _values[key];
    public IReadOnlyDictionary<string, object> Values => _values;
    public IReadOnlyList<string> Keys => _keys;
    IEnumerable<string> IReadOnlyDictionary<string, object>.Keys => _keys;
    IEnumerable<object> IReadOnlyDictionary<string, object>.Values => _values.Values;
    public int Count => _values.Count;
    public bool ContainsKey(string key) => _values.ContainsKey(key);
    public bool TryGetValue(string key, out object value) => _values.TryGetValue(key, out value!);
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _values.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _values.GetEnumerator();

    public T Get<T>(string key) => (T)_values[key];
    public bool TryGet<T>(string key, out T value)
    {
        if (_values.TryGetValue(key, out var raw))
        {
            if (raw is T typed)
            {
                value = typed;
                return true;
            }
            if (raw == null)
            {
                value = default!;
                return true;
            }
        }
        value = default!;
        return false;
    }

    public T GetCaseInsensitive<T>(string key)
    {
        var kv = _values.First(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        return (T)kv.Value;
    }

    public bool TryGetCaseInsensitive<T>(string key, out T value)
    {
        foreach (var kv in _values)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is T typed)
            {
                value = typed;
                return true;
            }
        }
        value = default!;
        return false;
    }
}

#endregion

[Collection("DriverGcBenchmarks")]
public class Neo4JDriverExhaustiveTests
{
    private readonly ITestOutputHelper _output;

    public Neo4JDriverExhaustiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Neo4JUtils_GetENeo4JDbType_And_ToDbType_ShouldSupportAllTypes()
    {
        Assert.Equal(ENeo4jDbType.String, Neo4JUtils.GetENeo4JDbType(typeof(string)));
        Assert.Equal(ENeo4jDbType.String, Neo4JUtils.GetENeo4JDbType(typeof(Guid)));
        Assert.Equal(ENeo4jDbType.String, Neo4JUtils.GetENeo4JDbType(typeof(Guid?)));
        Assert.Equal(ENeo4jDbType.String, Neo4JUtils.GetENeo4JDbType(typeof(char)));

        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(byte)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(sbyte)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(short)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(ushort)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(int)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(uint)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(long)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(ulong)));
        Assert.Equal(ENeo4jDbType.Integer, Neo4JUtils.GetENeo4JDbType(typeof(ENeo4JTestRelationKind)));

        Assert.Equal(ENeo4jDbType.Boolean, Neo4JUtils.GetENeo4JDbType(typeof(bool)));
        Assert.Equal(ENeo4jDbType.Float, Neo4JUtils.GetENeo4JDbType(typeof(float)));
        Assert.Equal(ENeo4jDbType.Float, Neo4JUtils.GetENeo4JDbType(typeof(double)));
        Assert.Equal(ENeo4jDbType.Float, Neo4JUtils.GetENeo4JDbType(typeof(decimal)));
        Assert.Equal(ENeo4jDbType.Bytes, Neo4JUtils.GetENeo4JDbType(typeof(byte[])));

        Assert.Equal(ENeo4jDbType.LocalDateTime, Neo4JUtils.GetENeo4JDbType(typeof(DateTime)));
        Assert.Equal(ENeo4jDbType.DateTime, Neo4JUtils.GetENeo4JDbType(typeof(DateTimeOffset)));
        Assert.Equal(ENeo4jDbType.Date, Neo4JUtils.GetENeo4JDbType(typeof(DateOnly)));
        Assert.Equal(ENeo4jDbType.LocalTime, Neo4JUtils.GetENeo4JDbType(typeof(TimeOnly)));
        Assert.Equal(ENeo4jDbType.Time, Neo4JUtils.GetENeo4JDbType(typeof(OffsetTime)));
        Assert.Equal(ENeo4jDbType.Duration, Neo4JUtils.GetENeo4JDbType(typeof(TimeSpan)));
        Assert.Equal(ENeo4jDbType.Duration, Neo4JUtils.GetENeo4JDbType(typeof(Duration)));
        Assert.Equal(ENeo4jDbType.Point, Neo4JUtils.GetENeo4JDbType(typeof(Point)));
        Assert.Equal(ENeo4jDbType.Node, Neo4JUtils.GetENeo4JDbType(typeof(INode)));
        Assert.Equal(ENeo4jDbType.Relationship, Neo4JUtils.GetENeo4JDbType(typeof(IRelationship)));
        Assert.Equal(ENeo4jDbType.Path, Neo4JUtils.GetENeo4JDbType(typeof(IPath)));

        Assert.Equal(ENeo4jDbType.List, Neo4JUtils.GetENeo4JDbType(typeof(string[])));
        Assert.Equal(ENeo4jDbType.List, Neo4JUtils.GetENeo4JDbType(typeof(List<int>)));
        Assert.Equal(ENeo4jDbType.List, Neo4JUtils.GetENeo4JDbType(typeof(HashSet<string>)));
        Assert.Equal(ENeo4jDbType.List, Neo4JUtils.GetENeo4JDbType(typeof(ISet<int>)));
        Assert.Equal(ENeo4jDbType.Map, Neo4JUtils.GetENeo4JDbType(typeof(Dictionary<string, object>)));
        Assert.Equal(ENeo4jDbType.Map, Neo4JUtils.GetENeo4JDbType(typeof(IReadOnlyDictionary<string, string>)));

        Assert.Equal(DbType.Byte, typeof(byte).ToDbType());
        Assert.Equal(DbType.Int16, typeof(short).ToDbType());
        Assert.Equal(DbType.Time, typeof(TimeSpan).ToDbType());
        Assert.Equal(DbType.StringFixedLength, typeof(char).ToDbType());
    }

    [Fact]
    public void Neo4JUtils_NormalizeToCypherValue_ShouldHandleTemporalEnumsCollectionsAndComplexObjects()
    {
        Assert.Null(Neo4JUtils.NormalizeToCypherValue(null));
        Assert.Null(Neo4JUtils.NormalizeToCypherValue(DBNull.Value));
        Assert.Equal(2, Neo4JUtils.NormalizeToCypherValue(ENeo4JTestRelationKind.Colleague));

        var guid = Guid.NewGuid();
        Assert.Equal(guid.ToString(), Neo4JUtils.NormalizeToCypherValue(guid));
        Assert.Equal("2026-12-06", Neo4JUtils.NormalizeToCypherValue(new DateOnly(2026, 12, 6)));
        Assert.Equal("14:30:00.0000000", Neo4JUtils.NormalizeToCypherValue(new TimeOnly(14, 30, 0)));
        Assert.Equal("01:02:03", Neo4JUtils.NormalizeToCypherValue(new TimeSpan(1, 2, 3)));
        Assert.Equal("A", Neo4JUtils.NormalizeToCypherValue('A'));
        Assert.Equal(123.45, Neo4JUtils.NormalizeToCypherValue(123.45m));

        // Nested list
        var nestedList = Neo4JUtils.NormalizeToCypherValue(new List<object?> { ENeo4JTestRelationKind.Friend, new DateOnly(2026, 1, 1) });
        var listResult = Assert.IsType<List<object?>>(nestedList);
        Assert.Equal(1, listResult[0]);
        Assert.Equal("2026-01-01", listResult[1]);

        // Nested dictionary
        var nestedMap = Neo4JUtils.NormalizeToCypherValue(new Dictionary<string, object?> { ["id"] = guid, ["ts"] = TimeSpan.FromSeconds(30) });
        var mapResult = Assert.IsType<Dictionary<string, object?>>(nestedMap);
        Assert.Equal(guid.ToString(), mapResult["id"]);
        Assert.Equal("00:00:30", mapResult["ts"]);

        // Complex POCO -> Cypher Map
        var poco = new Neo4JComplexParamDto
        {
            Name = "Alice",
            ExternalId = guid,
            JoinDate = new DateOnly(2026, 5, 20),
            Kind = ENeo4JTestRelationKind.Friend,
            Tags = ["graph", "aiot"]
        };
        var normalizedPoco = Assert.IsType<Dictionary<string, object?>>(Neo4JUtils.NormalizeToCypherValue(poco));
        Assert.Equal("Alice", normalizedPoco["Name"]);
        Assert.Equal(guid.ToString(), normalizedPoco["ExternalId"]);
        Assert.Equal("2026-05-20", normalizedPoco["JoinDate"]);
        Assert.Equal(1, normalizedPoco["Kind"]);
        var tags = Assert.IsType<List<object?>>(normalizedPoco["Tags"]);
        Assert.Equal(new object?[] { "graph", "aiot" }, tags);
    }

    [Fact]
    public void Neo4JResultSetWrapper_AllTypes_GraphEntities_Temporal_And_DynamicILEmit_ToObject()
    {
        // Null and empty safety
        var nullWrapper = new Neo4JResultSetWrapper(null);
        Assert.False(nullWrapper.Status);
        Assert.Empty(nullWrapper.Rows);

        var emptyWrapper = new Neo4JResultSetWrapper(new List<IRecord>());
        Assert.True(emptyWrapper.Status);
        Assert.Empty(emptyWrapper.Rows);
        Assert.Null(emptyWrapper.ToFirstOrDefault<Neo4JBenchModel>());

        var guid = Guid.NewGuid();
        var rawBytes = new byte[] { 0x01, 0x02, 0x03 };
        var nodeA = new FakeNeo4JNode("4:abc:1", ["Person", "Doctor"], new Dictionary<string, object>
        {
            ["name"] = "Dr. Strange",
            ["joined"] = new LocalDate(2025, 1, 15)
        });
        var nodeB = new FakeNeo4JNode("4:abc:2", ["Hospital"], new Dictionary<string, object>
        {
            ["name"] = "Central"
        });
        var rel = new FakeNeo4JRelationship("5:abc:10", "WORKS_AT", nodeA.ElementId, nodeB.ElementId,
            new Dictionary<string, object> { ["since"] = 2020L });
        var path = new FakeNeo4JPath([nodeA, nodeB], [rel]);

        var record = new FakeNeo4JRecord(new Dictionary<string, object>
        {
            ["IntVal"] = 42,
            ["LongVal"] = 9999999999L,
            ["ShortVal"] = (short)123,
            ["ByteVal"] = (byte)200,
            ["FloatVal"] = 3.5f,
            ["DoubleVal"] = 99.125,
            ["DecimalVal"] = 456.78m,
            ["BoolVal"] = true,
            ["StringVal"] = "Neo4j-UDAL",
            ["GuidVal"] = guid.ToString(),
            ["BytesVal"] = rawBytes,
            ["LocalDateTimeVal"] = new LocalDateTime(2026, 12, 6, 10, 20, 30, 500_000_000),
            ["ZonedDateTimeVal"] = new ZonedDateTime(new DateTimeOffset(2026, 12, 6, 10, 20, 30, TimeSpan.FromHours(7))),
            ["LocalDateVal"] = new LocalDate(2026, 12, 6),
            ["LocalTimeVal"] = new LocalTime(14, 30, 45, 250_000_000),
            ["OffsetTimeVal"] = new OffsetTime(8, 15, 0, 0, 7 * 3600),
            ["DurationVal"] = new Duration(0, 1, 3600, 500_000_000),
            ["Kind"] = (int)ENeo4JTestRelationKind.Colleague,
            ["NullableInt"] = null!,
            ["NullableString"] = DBNull.Value,
            ["StringList"] = new List<object> { "a", "b", "c" },
            ["IntSet"] = new List<object> { 10, 20, 20, 30 },
            ["PointMap"] = new Point(4979, 105.85, 21.02, 12.5),
            ["NodeMap"] = nodeA,
            ["RelMap"] = rel,
            ["PathMap"] = path
        });

        var wrapper = new Neo4JResultSetWrapper([record]);
        Assert.True(wrapper.Status);
        Assert.Single(wrapper.Rows);

        var mapped = wrapper.ToFirstOrDefault<Neo4JAllTypesModel>();
        Assert.NotNull(mapped);
        Assert.Equal(42, mapped!.IntVal);
        Assert.Equal(9999999999L, mapped.LongVal);
        Assert.Equal((short)123, mapped.ShortVal);
        Assert.Equal((byte)200, mapped.ByteVal);
        Assert.Equal(3.5f, mapped.FloatVal, 3);
        Assert.Equal(99.125, mapped.DoubleVal, 5);
        Assert.Equal(456.78m, mapped.DecimalVal);
        Assert.True(mapped.BoolVal);
        Assert.Equal("Neo4j-UDAL", mapped.StringVal);
        Assert.Equal(guid, mapped.GuidVal);
        Assert.Equal(rawBytes, mapped.BytesVal);
        Assert.Equal(new DateTime(2026, 12, 6, 10, 20, 30, 500), mapped.LocalDateTimeVal);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 10, 20, 30, TimeSpan.FromHours(7)), mapped.ZonedDateTimeVal);
        Assert.Equal(new DateOnly(2026, 12, 6), mapped.LocalDateVal);
        Assert.Equal(new TimeOnly(14, 30, 45, 250), mapped.LocalTimeVal);
        Assert.Equal(new TimeOnly(8, 15, 0), mapped.OffsetTimeVal);
        Assert.Equal(TimeSpan.FromDays(1) + TimeSpan.FromHours(1) + TimeSpan.FromMilliseconds(500), mapped.DurationVal);
        Assert.Equal(ENeo4JTestRelationKind.Colleague, mapped.Kind);
        Assert.Null(mapped.NullableInt);
        Assert.Null(mapped.NullableString);
        Assert.Equal(["a", "b", "c"], mapped.StringList);
        Assert.Equal(new HashSet<int> { 10, 20, 30 }, mapped.IntSet);

        // Spatial Point
        Assert.Equal(4979, mapped.PointMap["srid"]);
        Assert.Equal(105.85, mapped.PointMap["x"]);
        Assert.Equal(21.02, mapped.PointMap["y"]);
        Assert.Equal(12.5, mapped.PointMap["z"]);

        // Graph Node, Relationship, Path
        Assert.Equal("4:abc:1", mapped.NodeMap["_neo4j_element_id"]);
        Assert.Equal("Dr. Strange", mapped.NodeMap["name"]);
        Assert.Equal(new DateOnly(2025, 1, 15), mapped.NodeMap["joined"]);

        Assert.Equal("WORKS_AT", mapped.RelMap["_neo4j_type"]);
        Assert.Equal(2020L, mapped.RelMap["since"]);

        var pathNodes = Assert.IsType<List<object?>>(mapped.PathMap["_neo4j_nodes"]);
        var pathRels = Assert.IsType<List<object?>>(mapped.PathMap["_neo4j_relationships"]);
        Assert.Equal(2, pathNodes.Count);
        Assert.Single(pathRels);

        // ColumnCollection bounds safety
        var byIdx = wrapper.Columns.GetColumnWrapperByIndexes([-1, 0, 9999]);
        Assert.Single(byIdx);
        Assert.True(byIdx.ContainsKey(0));
    }

    [Fact]
    public void Neo4JResultSetWrapper_DynamicILEmit_10000Iterations_Performance_And_ZeroGCGen2()
    {
        var record = new FakeNeo4JRecord(new Dictionary<string, object>
        {
            ["Id"] = 777L,
            ["Name"] = "GraphNode",
            ["Weight"] = 42.5,
            ["Active"] = true
        });
        var wrapper = new Neo4JResultSetWrapper([record]);

        var warmup = wrapper.ToFirstOrDefault<Neo4JBenchModel>();
        Assert.NotNull(warmup);
        Assert.Equal(777L, warmup!.Id);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen2Before = GC.CollectionCount(2);
        var sw = Stopwatch.StartNew();

        const int iterations = 10_000;
        for (int i = 0; i < iterations; i++)
        {
            var obj = wrapper.ToFirstOrDefault<Neo4JBenchModel>();
            if (obj == null || obj.Id != 777L) throw new InvalidOperationException("Mapping mismatch");
        }

        sw.Stop();
        int gen2Delta = GC.CollectionCount(2) - gen2Before;
        double opsPerSec = iterations / sw.Elapsed.TotalSeconds;

        _output.WriteLine($"Neo4j IL Emit 10k iterations: {sw.ElapsedMilliseconds}ms ({opsPerSec:N0} ops/s), Gen2 delta: {gen2Delta}");
        Assert.Equal(0, gen2Delta);
        Assert.True(opsPerSec > 10_000, $"Expected > 10,000 ops/s, got {opsPerSec:N0}");
    }
}
