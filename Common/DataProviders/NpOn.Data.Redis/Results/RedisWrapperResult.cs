using System.Collections;
using System.Data;
using System.Text.Json;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using StackExchange.Redis;

namespace Common.Infrastructures.NpOn.RedisExtCm.Results;

/// <summary>
/// A container class to wrap the RedisValue struct, allowing it to be used as a reference type.
/// </summary>
public class RedisValueContainer
{
    public RedisValue SingleValue { get; }
    public RedisValue[]? Values { get; }
    public bool HasValue => IsSingle ? SingleValue.HasValue : (Values?.Length > 0);
    public bool IsSingle { get; }

    public RedisValueContainer(RedisValue value)
    {
        SingleValue = value;
        IsSingle = true;
    }

    public RedisValueContainer(RedisValue[] values)
    {
        Values = values;
        IsSingle = false;
    }
}

/// <summary>
/// A generic wrapper for Redis value results. Can act as a single row or a table depending on the content.
/// </summary>
public class RedisValueWrapper : NpOnWrapperResult<RedisValueContainer, IReadOnlyDictionary<string, INpOnCell>>,
    INpOnRowWrapper, INpOnTableWrapper
{
    public RedisValueWrapper(RedisValueContainer parent) : base(parent)
    {
        if (!parent.HasValue)
        {
            SetFail(EDbError.RedisValueIsNull);
        }
        else
        {
            SetSuccess();
        }
    }

    /// <summary>
    /// Creates the result dictionary. For a single value, it's a one-cell dictionary. For multiple values, it's the first value.
    /// </summary>
    protected override IReadOnlyDictionary<string, INpOnCell> CreateResult()
    {
        var valueToUse = Parent.IsSingle ? Parent.SingleValue : (Parent.Values?.FirstOrDefault() ?? RedisValue.Null);
        var cellValue = valueToUse.HasValue ? valueToUse.ToString() : null;
        var cell = new NpOnCell<string?>(cellValue, System.Data.DbType.String, "redis:string");
        return new Dictionary<string, INpOnCell> { { "value", cell } };
    }

    /// <summary>
    /// Gets the first value as the specified type.
    /// </summary>
    public T? As<T>()
    {
        var valueToUse = Parent.IsSingle ? Parent.SingleValue : (Parent.Values?.FirstOrDefault() ?? RedisValue.Null);
        if (!valueToUse.HasValue) return default;

        return valueToUse.As<T>();
    }

    /// <summary>
    /// Gets all values as an array of the specified type.
    /// </summary>
    public T?[]? AsArray<T>()
    {
        if (Parent.IsSingle)
        {
            return Parent.SingleValue.HasValue ? new[] { As<T>() } : Array.Empty<T?>();
        }

        return Parent.Values?.Select(v => v.As<T>()).ToArray();
    }

    // INpOnRowWrapper implementation (returns the first value/row)
    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper()
    {
        return Result;
    }

    // INpOnTableWrapper implementation (for single or multiple values)
    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers
    {
        get
        {
            if (Parent.IsSingle)
            {
                return Parent.SingleValue.HasValue
                    ? new Dictionary<int, INpOnRowWrapper?> { { 0, this } }
                    : new Dictionary<int, INpOnRowWrapper?>();
            }

            return Parent.Values?.Select((value, index) => new { value, index })
                .ToDictionary(
                    item => item.index,
                    item => (INpOnRowWrapper?)new RedisValueWrapper(new RedisValueContainer(item.value))
                ) ?? new Dictionary<int, INpOnRowWrapper?>();
        }
    }

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotImplementedException("Collection wrapper is not supported for a simple list of Redis values.");
}

/// <summary>
/// Wraps the result of a Redis HGETALL command (a collection of hash entries).
/// </summary>
public class RedisHashWrapper : NpOnWrapperResult<HashEntry[], IReadOnlyDictionary<string, INpOnCell>>,
    INpOnTableWrapper, INpOnRowWrapper
{
    public RedisHashWrapper(HashEntry[]? parent) : base(parent ?? Array.Empty<HashEntry>())
    {
        if (parent is not { Length: > 0 })
        {
            SetFail(EDbError.RedisValueIsNull);
            return;
        }

        SetSuccess();
    }

    protected override IReadOnlyDictionary<string, INpOnCell> CreateResult()
    {
        var dict = new Dictionary<string, INpOnCell>(Parent.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Parent)
        {
            var val = entry.Value.HasValue ? entry.Value.ToString() : null;
            dict[entry.Name.ToString()] = new NpOnCell<string?>(val, System.Data.DbType.String, "redis:string");
        }
        return dict;
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers =>
        new Dictionary<int, INpOnRowWrapper?> { { 0, this } };

    public INpOnCollectionWrapper CollectionWrappers => new RedisHashFieldCollection(Parent);

    /// <summary>
    /// Implements INpOnRowWrapper to allow the hash to be treated as a single row.
    /// </summary>
    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper()
    {
        return Result;
    }
}

/// <summary>
/// Represents the collection of fields within a Redis Hash, allowing access by field name.
/// This mimics the column collection in a database table.
/// </summary>
public class RedisHashFieldCollection : IReadOnlyDictionary<string, INpOnCell>, INpOnCollectionWrapper
{
    private readonly IReadOnlyDictionary<string, INpOnCell> _fields;

    public RedisHashFieldCollection(HashEntry[]? hashEntries)
    {
        if (hashEntries == null)
        {
            _fields = new Dictionary<string, INpOnCell>();
            return;
        }

        var fields = new Dictionary<string, INpOnCell>(hashEntries.Length);
        foreach (var entry in hashEntries)
        {
            var val = entry.Value.HasValue ? entry.Value.ToString() : null;
            fields[entry.Name.ToString()] = new NpOnCell<string?>(val, System.Data.DbType.String, "redis:string");
        }
        _fields = fields;
    }

    // IReadOnlyDictionary implementation
    public INpOnCell this[string key] => _fields[key];
    public IEnumerable<string> Keys => _fields.Keys;
    public IEnumerable<INpOnCell> Values => _fields.Values;
    public int Count => _fields.Count;
    public bool ContainsKey(string key) => _fields.ContainsKey(key);
    public bool TryGetValue(string key, out INpOnCell value) => _fields.TryGetValue(key, out value);
    public IEnumerator<KeyValuePair<string, INpOnCell>> GetEnumerator() => _fields.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // INpOnCollectionWrapper implementation
    public IReadOnlyDictionary<int, INpOnColumnWrapper?> GetColumnWrapperByIndexes(int[] indexes)
    {
        // Not applicable for Redis Hash, which is key-based, not index-based.
        return new Dictionary<int, INpOnColumnWrapper?>(0);
    }

    public IReadOnlyDictionary<string, INpOnColumnWrapper?> GetColumnWrapperByColumnNames(string[]? columnNames = null)
    {
        // Not applicable for Redis Hash.
        return new Dictionary<string, INpOnColumnWrapper?>(0);
    }
}

/// <summary>
/// Table wrapper for Redis JSON/Hash payloads that expands JSON objects into column cells
/// for Dynamic IL Emit (.ToList&lt;T&gt;() / .ToFirstOrDefault&lt;T&gt;()) and falls back to "value" for scalar strings.
/// </summary>
public sealed class RedisJsonTableWrapper : NpOnWrapperResult, INpOnTableWrapper
{
    private sealed class RedisJsonRowWrapper(IReadOnlyDictionary<string, INpOnCell> cells) : INpOnRowWrapper
    {
        public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => cells;
    }

    private readonly Dictionary<int, INpOnRowWrapper?> _rows;

    public RedisJsonTableWrapper()
    {
        _rows = new Dictionary<int, INpOnRowWrapper?>();
        SetSuccess();
    }

    public RedisJsonTableWrapper(IReadOnlyList<IReadOnlyDictionary<string, INpOnCell>> rows)
    {
        _rows = new Dictionary<int, INpOnRowWrapper?>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            _rows[i] = new RedisJsonRowWrapper(rows[i]);
        }
        SetSuccess();
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rows;

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotImplementedException("Collection wrapper is not supported for Redis JSON table results.");

    public static INpOnTableWrapper CreateEmptyTable() => new RedisJsonTableWrapper();

    public static IReadOnlyDictionary<string, INpOnCell> CreateRowFromHashEntries(
        HashEntry[] entries,
        int? totalRowCount = null)
    {
        var dict = new Dictionary<string, INpOnCell>(
            entries.Length + (totalRowCount.HasValue ? 1 : 0),
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            if (entry.Name.IsNullOrEmpty) continue;
            string? val = entry.Value.HasValue ? entry.Value.ToString() : null;
            dict[entry.Name.ToString()] = new NpOnCell<string?>(val, DbType.String, "redis:string");
        }

        if (totalRowCount.HasValue && !dict.ContainsKey("total_row"))
        {
            dict["total_row"] = new NpOnCell<int>(totalRowCount.Value, DbType.Int32, "redis:int32");
        }

        return dict;
    }

    public static INpOnWrapperResult FromExecuteResult(INpOnWrapperResult? rawResult, ERedisCommand commandType)
    {
        if (rawResult == null)
        {
            return new RedisJsonTableWrapper().SetFail(EDbError.RedisValueIsNull);
        }

        // Empty read result (key not found / empty set / empty hash) -> Status = true, 0 rows
        if (!rawResult.Status)
        {
            bool isEmptyRead = commandType is ERedisCommand.Get or ERedisCommand.GetMany
                or ERedisCommand.SetMembers or ERedisCommand.HashGetAll
                or ERedisCommand.HashGetMany or ERedisCommand.RefHashGetAll or ERedisCommand.SetHashGetAll
                && string.Equals(rawResult.ErrorMessage, EDbError.RedisValueIsNull.ToString(), StringComparison.OrdinalIgnoreCase);

            if (!isEmptyRead && rawResult.ErrorMessage != null &&
                rawResult.ErrorMessage.Contains("RedisValueIsNull", StringComparison.OrdinalIgnoreCase))
            {
                isEmptyRead = commandType is ERedisCommand.Get or ERedisCommand.GetMany
                    or ERedisCommand.SetMembers or ERedisCommand.HashGetAll
                    or ERedisCommand.HashGetMany or ERedisCommand.RefHashGetAll or ERedisCommand.SetHashGetAll;
            }

            if (isEmptyRead)
            {
                return new RedisJsonTableWrapper();
            }

            var failed = new RedisJsonTableWrapper();
            if (rawResult.LastException != null)
                failed.SetFail(rawResult.LastException);
            else
                failed.SetFail(rawResult.ErrorMessage ?? "Redis command failed.");
            return failed;
        }

        if (rawResult is RedisJsonTableWrapper)
        {
            return rawResult;
        }

        if (commandType is ERedisCommand.Set or ERedisCommand.SetMany or ERedisCommand.Delete or ERedisCommand.DeleteMany
            or ERedisCommand.SetAdd or ERedisCommand.SetRemove or ERedisCommand.HashSet or ERedisCommand.Batch)
        {
            var ackRow = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase)
            {
                ["ok"] = new NpOnCell<bool>(true, DbType.Boolean, "redis:boolean")
            };
            return new RedisJsonTableWrapper([ackRow]);
        }

        if (rawResult is RedisHashWrapper hashWrapper)
        {
            return new RedisJsonTableWrapper([hashWrapper.Result]);
        }

        if (rawResult is RedisValueWrapper valWrapper)
        {
            var rows = new List<IReadOnlyDictionary<string, INpOnCell>>();
            if (valWrapper.Parent.IsSingle)
            {
                if (valWrapper.Parent.SingleValue.HasValue && !valWrapper.Parent.SingleValue.IsNull)
                {
                    rows.Add(ExpandRedisValue(valWrapper.Parent.SingleValue.ToString()));
                }
            }
            else if (valWrapper.Parent.Values != null)
            {
                foreach (var v in valWrapper.Parent.Values)
                {
                    if (v.HasValue && !v.IsNull)
                    {
                        rows.Add(ExpandRedisValue(v.ToString()));
                    }
                }
            }
            return new RedisJsonTableWrapper(rows);
        }

        if (rawResult is INpOnTableWrapper)
        {
            return rawResult;
        }

        return new RedisJsonTableWrapper();
    }

    private static IReadOnlyDictionary<string, INpOnCell> ExpandRedisValue(string rawValue)
    {
        var trimmed = rawValue.AsSpan().Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '{' && trimmed[^1] == '}')
        {
            try
            {
                using var doc = JsonDocument.Parse(rawValue);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var dict = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase);
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        dict[prop.Name] = CreateCellFromJsonElement(prop.Value);
                    }
                    return dict;
                }
            }
            catch
            {
                // Fall back to scalar value cell
            }
        }

        return new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = new NpOnCell<string?>(rawValue, DbType.String, "redis:string")
        };
    }

    private static INpOnCell CreateCellFromJsonElement(JsonElement elem)
    {
        return elem.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined =>
                new NpOnCell<object?>(null, DbType.Object, "redis:null"),
            JsonValueKind.String =>
                new NpOnCell<string?>(elem.GetString(), DbType.String, "redis:string"),
            JsonValueKind.True or JsonValueKind.False =>
                new NpOnCell<bool>(elem.GetBoolean(), DbType.Boolean, "redis:boolean"),
            JsonValueKind.Number =>
                elem.TryGetInt64(out long l)
                    ? new NpOnCell<long>(l, DbType.Int64, "redis:long")
                    : elem.TryGetDecimal(out decimal dec)
                        ? new NpOnCell<decimal>(dec, DbType.Decimal, "redis:decimal")
                        : new NpOnCell<double>(elem.GetDouble(), DbType.Double, "redis:double"),
            JsonValueKind.Array or JsonValueKind.Object =>
                new NpOnCell<string?>(elem.GetRawText(), DbType.String, "redis:json"),
            _ => new NpOnCell<string?>(elem.GetRawText(), DbType.String, "redis:json")
        };
    }
}