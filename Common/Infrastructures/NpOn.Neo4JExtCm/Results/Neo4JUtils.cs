using System.Collections;
using System.Data;
using System.Reflection;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Infrastructures.NpOn.Neo4JExtCm.Results;

public static class Neo4JUtils
{
    public static object? NormalizeNeo4JValue(object? value)
    {
        if (value == null || value is DBNull) return null;

        return value switch
        {
            Neo4j.Driver.INode node => NormalizeNode(node),
            Neo4j.Driver.IRelationship rel => NormalizeRelationship(rel),
            Neo4j.Driver.IPath path => NormalizePath(path),
            Neo4j.Driver.ZonedDateTime zdt => zdt.ToDateTimeOffset(),
            Neo4j.Driver.LocalDateTime ldt => new DateTime(ldt.Year, ldt.Month, ldt.Day,
                ldt.Hour, ldt.Minute, ldt.Second).AddTicks(ldt.Nanosecond / 100),
            Neo4j.Driver.LocalDate ld => new DateOnly(ld.Year, ld.Month, ld.Day),
            Neo4j.Driver.LocalTime lt => new TimeOnly(lt.Hour, lt.Minute, lt.Second)
                .Add(TimeSpan.FromTicks(lt.Nanosecond / 100)),
            Neo4j.Driver.OffsetTime ot => new TimeOnly(ot.Hour, ot.Minute, ot.Second)
                .Add(TimeSpan.FromTicks(ot.Nanosecond / 100)),
            Neo4j.Driver.Point point => new Dictionary<string, object?>
            {
                ["srid"] = point.SrId,
                ["x"] = point.X,
                ["y"] = point.Y,
                ["z"] = point.Z
            },
            Neo4j.Driver.Duration dur => TimeSpan.FromSeconds(
                dur.Seconds + dur.Months * 30.436875 * 86400 + dur.Days * 86400)
                + TimeSpan.FromTicks(dur.Nanos / 100),
            byte[] bytes => bytes,
            IDictionary<string, object?> map => map.ToDictionary(kv => kv.Key, kv => NormalizeNeo4JValue(kv.Value)),
            IReadOnlyDictionary<string, object> roMap => roMap.ToDictionary(kv => kv.Key, kv => NormalizeNeo4JValue(kv.Value)),
            IList<object?> list => list.Select(NormalizeNeo4JValue).ToList(),
            IReadOnlyList<object> roList => roList.Select(NormalizeNeo4JValue).ToList(),
            _ => value
        };
    }

    private static Dictionary<string, object?> NormalizeNode(Neo4j.Driver.INode node)
    {
        var dict = new Dictionary<string, object?>
        {
            ["_neo4j_element_id"] = node.ElementId,
            ["_neo4j_labels"] = node.Labels.ToList()
        };
        foreach (var prop in node.Properties)
        {
            dict[prop.Key] = NormalizeNeo4JValue(prop.Value);
        }
        return dict;
    }

    private static Dictionary<string, object?> NormalizeRelationship(Neo4j.Driver.IRelationship rel)
    {
        var dict = new Dictionary<string, object?>
        {
            ["_neo4j_element_id"] = rel.ElementId,
            ["_neo4j_type"] = rel.Type,
            ["_neo4j_start_element_id"] = rel.StartNodeElementId,
            ["_neo4j_end_element_id"] = rel.EndNodeElementId
        };
        foreach (var prop in rel.Properties)
        {
            dict[prop.Key] = NormalizeNeo4JValue(prop.Value);
        }
        return dict;
    }

    private static Dictionary<string, object?> NormalizePath(Neo4j.Driver.IPath path)
    {
        return new Dictionary<string, object?>
        {
            ["_neo4j_nodes"] = path.Nodes.Select(n => (object?)NormalizeNode(n)).ToList(),
            ["_neo4j_relationships"] = path.Relationships.Select(r => (object?)NormalizeRelationship(r)).ToList()
        };
    }

    public static object? NormalizeToCypherValue(object? raw)
    {
        if (raw == null || raw == DBNull.Value) return null;

        var rawType = raw.GetType();

        if (rawType.IsEnum)
            return Convert.ChangeType(raw, Enum.GetUnderlyingType(rawType));

        if (raw is Guid g)
            return g.AsDefaultString();

        if (raw is DateTime dt)
            return dt.ToUniversalTime().ToString("O");

        if (raw is DateTimeOffset dto)
            return dto.ToString("O");

        if (raw is DateOnly d)
            return d.ToString("O");

        if (raw is TimeOnly t)
            return t.ToString("O");

        if (raw is TimeSpan ts)
            return ts.ToString("c");

        if (raw is char c)
            return c.ToString();

        if (raw is decimal dec)
            return Convert.ToDouble(dec);

        if (raw is string || raw is byte[] || rawType.IsPrimitive)
            return raw;

        // Pass through native Neo4j temporal/spatial driver types
        if (raw is Neo4j.Driver.LocalDate or Neo4j.Driver.LocalTime or Neo4j.Driver.OffsetTime
            or Neo4j.Driver.LocalDateTime or Neo4j.Driver.ZonedDateTime or Neo4j.Driver.Duration
            or Neo4j.Driver.Point)
            return raw;

        if (raw is IDictionary dict)
        {
            var normalizedMap = new Dictionary<string, object?>(dict.Count);
            foreach (DictionaryEntry entry in dict)
            {
                var key = entry.Key?.ToString() ?? string.Empty;
                normalizedMap[key] = NormalizeToCypherValue(entry.Value);
            }
            return normalizedMap;
        }

        if (raw is IEnumerable enumerable)
        {
            var normalizedList = new List<object?>();
            foreach (var item in enumerable)
            {
                normalizedList.Add(NormalizeToCypherValue(item));
            }
            return normalizedList;
        }

        // Complex objects -> Cypher map (Dictionary<string, object?>)
        var props = rawType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0);
        var map = new Dictionary<string, object?>();
        foreach (var prop in props)
        {
            map[prop.Name] = NormalizeToCypherValue(prop.GetValue(raw));
        }
        return map;
    }

    public static ENeo4jDbType GetENeo4JDbType(Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type) ?? type;
        if (underlyingType.IsEnum)
            underlyingType = Enum.GetUnderlyingType(underlyingType);

        if (underlyingType == typeof(string) || underlyingType == typeof(Guid) || underlyingType == typeof(char))
            return ENeo4jDbType.String;

        if (underlyingType == typeof(byte) || underlyingType == typeof(sbyte) ||
            underlyingType == typeof(short) || underlyingType == typeof(ushort) ||
            underlyingType == typeof(int) || underlyingType == typeof(uint) ||
            underlyingType == typeof(long) || underlyingType == typeof(ulong))
            return ENeo4jDbType.Integer;

        if (underlyingType == typeof(bool)) return ENeo4jDbType.Boolean;
        if (underlyingType == typeof(decimal) || underlyingType == typeof(double) || underlyingType == typeof(float))
            return ENeo4jDbType.Float;
        if (underlyingType == typeof(byte[])) return ENeo4jDbType.Bytes;
        if (underlyingType == typeof(DateTime) || underlyingType == typeof(Neo4j.Driver.LocalDateTime))
            return ENeo4jDbType.LocalDateTime;
        if (underlyingType == typeof(DateTimeOffset) || underlyingType == typeof(Neo4j.Driver.ZonedDateTime))
            return ENeo4jDbType.DateTime;
        if (underlyingType == typeof(DateOnly) || underlyingType == typeof(Neo4j.Driver.LocalDate))
            return ENeo4jDbType.Date;
        if (underlyingType == typeof(TimeOnly) || underlyingType == typeof(Neo4j.Driver.LocalTime))
            return ENeo4jDbType.LocalTime;
        if (underlyingType == typeof(Neo4j.Driver.OffsetTime))
            return ENeo4jDbType.Time;
        if (underlyingType == typeof(TimeSpan) || underlyingType == typeof(Neo4j.Driver.Duration))
            return ENeo4jDbType.Duration;
        if (underlyingType == typeof(Neo4j.Driver.Point))
            return ENeo4jDbType.Point;
        if (typeof(Neo4j.Driver.INode).IsAssignableFrom(underlyingType))
            return ENeo4jDbType.Node;
        if (typeof(Neo4j.Driver.IRelationship).IsAssignableFrom(underlyingType))
            return ENeo4jDbType.Relationship;
        if (typeof(Neo4j.Driver.IPath).IsAssignableFrom(underlyingType))
            return ENeo4jDbType.Path;

        if (underlyingType.IsArray) return ENeo4jDbType.List;

        if (underlyingType.IsGenericType)
        {
            var genDef = underlyingType.GetGenericTypeDefinition();
            if (genDef == typeof(List<>) || genDef == typeof(IList<>) || genDef == typeof(IReadOnlyList<>) ||
                genDef == typeof(IEnumerable<>) || genDef == typeof(ICollection<>) || genDef == typeof(IReadOnlyCollection<>) ||
                genDef == typeof(HashSet<>) || genDef == typeof(ISet<>) || genDef == typeof(IReadOnlySet<>))
                return ENeo4jDbType.List;
            if (genDef == typeof(Dictionary<,>) || genDef == typeof(IDictionary<,>) || genDef == typeof(IReadOnlyDictionary<,>))
                return ENeo4jDbType.Map;
        }

        return ENeo4jDbType.Unknown;
    }

    public static Type InferDotNetType(object? value)
    {
        if (value == null || value is DBNull) return typeof(object);

        return value switch
        {
            bool => typeof(bool),
            int => typeof(int),
            long => typeof(long),
            short => typeof(short),
            byte => typeof(byte),
            sbyte => typeof(sbyte),
            float => typeof(float),
            double => typeof(double),
            decimal => typeof(decimal),
            string => typeof(string),
            byte[] => typeof(byte[]),
            Neo4j.Driver.INode => typeof(Dictionary<string, object?>),
            Neo4j.Driver.IRelationship => typeof(Dictionary<string, object?>),
            Neo4j.Driver.IPath => typeof(Dictionary<string, object?>),
            Neo4j.Driver.ZonedDateTime => typeof(DateTimeOffset),
            Neo4j.Driver.LocalDateTime => typeof(DateTime),
            Neo4j.Driver.LocalDate => typeof(DateOnly),
            Neo4j.Driver.LocalTime => typeof(TimeOnly),
            Neo4j.Driver.OffsetTime => typeof(TimeOnly),
            Neo4j.Driver.Duration => typeof(TimeSpan),
            Neo4j.Driver.Point => typeof(Dictionary<string, object?>),
            IDictionary<string, object?> => typeof(Dictionary<string, object?>),
            IReadOnlyDictionary<string, object> => typeof(Dictionary<string, object?>),
            IList<object?> => typeof(List<object?>),
            IReadOnlyList<object> => typeof(List<object?>),
            _ => value.GetType()
        };
    }

    private static readonly Dictionary<Type, DbType> TypeMap = new()
    {
        [typeof(string)] = DbType.String,
        [typeof(char)] = DbType.StringFixedLength,
        [typeof(bool)] = DbType.Boolean,
        [typeof(byte)] = DbType.Byte,
        [typeof(sbyte)] = DbType.SByte,
        [typeof(short)] = DbType.Int16,
        [typeof(ushort)] = DbType.UInt16,
        [typeof(int)] = DbType.Int32,
        [typeof(uint)] = DbType.UInt32,
        [typeof(long)] = DbType.Int64,
        [typeof(ulong)] = DbType.UInt64,
        [typeof(float)] = DbType.Single,
        [typeof(double)] = DbType.Double,
        [typeof(decimal)] = DbType.Decimal,
        [typeof(DateTime)] = DbType.DateTime,
        [typeof(DateTimeOffset)] = DbType.DateTimeOffset,
        [typeof(DateOnly)] = DbType.Date,
        [typeof(TimeOnly)] = DbType.Time,
        [typeof(TimeSpan)] = DbType.Time,
        [typeof(Guid)] = DbType.Guid,
        [typeof(byte[])] = DbType.Binary,
        [typeof(object)] = DbType.Object,
    };

    public static DbType ToDbType(this Type type)
    {
        var nonNullableType = Nullable.GetUnderlyingType(type) ?? type;
        return nonNullableType.IsEnum ? DbType.Int32 : TypeMap.GetValueOrDefault(nonNullableType, DbType.Object);
    }
}
