using System.Collections;
using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;

namespace Common.Infrastructures.NpOn.ElasticSearchExtCm.Results;

/// <summary>
/// A container class to wrap the ElasticSearch response.
/// </summary>
public class ElasticSearchContainer
{
    public object? SingleValue { get; }
    public IEnumerable<object>? Values { get; }
    public bool HasValue => IsSingle ? SingleValue != null : (Values?.Any() ?? false);
    public bool IsSingle { get; }

    public ElasticSearchContainer(object? value)
    {
        SingleValue = value;
        IsSingle = true;
    }

    public ElasticSearchContainer(IEnumerable<object>? values)
    {
        Values = values;
        IsSingle = false;
    }
}

/// <summary>
/// A generic wrapper for ElasticSearch results.
/// </summary>
public class ElasticSearchWrapperResult :
    NpOnWrapperResult<ElasticSearchContainer, IReadOnlyDictionary<string, INpOnCell>>, INpOnRowWrapper,
    INpOnTableWrapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    public ElasticSearchWrapperResult(ElasticSearchContainer? parent, bool treatEmptyAsSuccess = false)
        : base(parent ?? new ElasticSearchContainer((object?)null))
    {
        if (parent == null || (!treatEmptyAsSuccess && !parent.HasValue))
        {
            SetFail(EDbError.ElasticSearchResponseIsNull);
        }
        else
        {
            SetSuccess();
        }
    }

    protected override IReadOnlyDictionary<string, INpOnCell> CreateResult()
    {
        var valueToUse = Parent.IsSingle ? Parent.SingleValue : Parent.Values?.FirstOrDefault();

        if (valueToUse == null || valueToUse is DBNull)
        {
            return new Dictionary<string, INpOnCell>
            {
                { "value", new NpOnCell<object?>(null, DbType.Object, "elasticsearch:null") }
            };
        }

        if (valueToUse is JsonDocument jsonDoc && jsonDoc.RootElement.ValueKind == JsonValueKind.Object)
        {
            return ExpandJsonObject(jsonDoc.RootElement);
        }

        if (valueToUse is JsonElement jsonElem && jsonElem.ValueKind == JsonValueKind.Object)
        {
            return ExpandJsonObject(jsonElem);
        }

        if (valueToUse is IDictionary dict)
        {
            var result = new Dictionary<string, INpOnCell>(dict.Count, StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in dict)
            {
                var key = entry.Key?.ToString() ?? string.Empty;
                result[key] = CreateCellFromObject(entry.Value);
            }
            return result;
        }

        if (valueToUse is string str)
        {
            var trimmed = str.AsSpan().Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '{' && trimmed[^1] == '}')
            {
                try
                {
                    using var parsedDoc = JsonDocument.Parse(str);
                    if (parsedDoc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        return ExpandJsonObject(parsedDoc.RootElement);
                    }
                }
                catch
                {
                    // Fall through to scalar string cell
                }
            }
        }

        return new Dictionary<string, INpOnCell>
        {
            { "value", CreateCellFromObject(valueToUse) }
        };
    }

    private static Dictionary<string, INpOnCell> ExpandJsonObject(JsonElement obj)
    {
        var result = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject())
        {
            result[prop.Name] = CreateCellFromJsonElement(prop.Value);
        }
        return result;
    }

    private static INpOnCell CreateCellFromJsonElement(JsonElement elem)
    {
        return elem.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined =>
                new NpOnCell<object?>(null, DbType.Object, "elasticsearch:null"),
            JsonValueKind.String =>
                new NpOnCell<string?>(elem.GetString(), DbType.String, "elasticsearch:string"),
            JsonValueKind.True or JsonValueKind.False =>
                new NpOnCell<bool>(elem.GetBoolean(), DbType.Boolean, "elasticsearch:boolean"),
            JsonValueKind.Number =>
                elem.TryGetInt64(out var l)
                    ? new NpOnCell<long>(l, DbType.Int64, "elasticsearch:long")
                    : elem.TryGetDecimal(out var dec)
                        ? new NpOnCell<decimal>(dec, DbType.Decimal, "elasticsearch:decimal")
                        : new NpOnCell<double>(elem.GetDouble(), DbType.Double, "elasticsearch:double"),
            JsonValueKind.Array or JsonValueKind.Object =>
                new NpOnCell<string?>(elem.GetRawText(), DbType.String, "elasticsearch:json"),
            _ => new NpOnCell<string?>(elem.GetRawText(), DbType.String, "elasticsearch:json")
        };
    }

    private static INpOnCell CreateCellFromObject(object? value)
    {
        if (value == null || value is DBNull)
            return new NpOnCell<object?>(null, DbType.Object, "elasticsearch:null");

        if (value is JsonElement elem)
            return CreateCellFromJsonElement(elem);

        if (value is JsonDocument doc)
            return CreateCellFromJsonElement(doc.RootElement);

        return value switch
        {
            string s => new NpOnCell<string?>(s, DbType.String, "elasticsearch:string"),
            bool b => new NpOnCell<bool>(b, DbType.Boolean, "elasticsearch:boolean"),
            int i => new NpOnCell<int>(i, DbType.Int32, "elasticsearch:int"),
            long l => new NpOnCell<long>(l, DbType.Int64, "elasticsearch:long"),
            double d => new NpOnCell<double>(d, DbType.Double, "elasticsearch:double"),
            float f => new NpOnCell<float>(f, DbType.Single, "elasticsearch:float"),
            decimal dec => new NpOnCell<decimal>(dec, DbType.Decimal, "elasticsearch:decimal"),
            Guid g => new NpOnCell<Guid>(g, DbType.Guid, "elasticsearch:guid"),
            DateTime dt => new NpOnCell<DateTime>(dt, DbType.DateTime, "elasticsearch:datetime"),
            DateTimeOffset dto => new NpOnCell<DateTimeOffset>(dto, DbType.DateTimeOffset, "elasticsearch:datetimeoffset"),
            DateOnly dOnly => new NpOnCell<DateOnly>(dOnly, DbType.Date, "elasticsearch:date"),
            TimeOnly tOnly => new NpOnCell<TimeOnly>(tOnly, DbType.Time, "elasticsearch:time"),
            TimeSpan ts => new NpOnCell<TimeSpan>(ts, DbType.Time, "elasticsearch:timespan"),
            byte[] bytes => new NpOnCell<byte[]>(bytes, DbType.Binary, "elasticsearch:binary"),
            _ => new NpOnCell<object?>(value, DbType.Object, "elasticsearch:object")
        };
    }

    private static T? ConvertValue<T>(object? value)
    {
        if (value == null || value is DBNull)
            return default;

        if (value is T tValue)
            return tValue;

        var targetType = typeof(T);
        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;

        try
        {
            if (value is JsonDocument doc)
                value = doc.RootElement;

            if (value is JsonElement elem)
            {
                if (elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    return default;

                if (underlyingType == typeof(string))
                    return (T?)(object?)(elem.ValueKind == JsonValueKind.String ? elem.GetString() : elem.GetRawText());

                try
                {
                    return elem.Deserialize<T>(JsonOptions);
                }
                catch
                {
                    var raw = elem.ValueKind == JsonValueKind.String ? elem.GetString() : elem.GetRawText();
                    var fallback = NpOnTypeConverter.ConvertDbValue(raw, targetType);
                    return fallback is T fb ? fb : default;
                }
            }

            if (value is string str)
            {
                if (underlyingType == typeof(string))
                    return (T)(object)str;

                if (underlyingType == typeof(byte[]))
                {
                    try
                    {
                        return (T)(object)Convert.FromBase64String(str);
                    }
                    catch
                    {
                        // Fall through to JSON array deserialization
                    }
                }

                // Complex types / JSON objects / JSON arrays
                var trimmed = str.AsSpan().Trim();
                if (trimmed.Length >= 2 && ((trimmed[0] == '{' && trimmed[^1] == '}') || (trimmed[0] == '[' && trimmed[^1] == ']')))
                {
                    return JsonSerializer.Deserialize<T>(str, JsonOptions);
                }
            }

            var converted = NpOnTypeConverter.ConvertDbValue(value, targetType);
            if (converted is T result)
                return result;

            return default;
        }
        catch
        {
            return default;
        }
    }

    public T? As<T>()
    {
        var valueToUse = Parent.IsSingle ? Parent.SingleValue : Parent.Values?.FirstOrDefault();
        return ConvertValue<T>(valueToUse);
    }

    public T?[]? AsArray<T>()
    {
        if (Parent.IsSingle)
        {
            return Parent.SingleValue != null ? [As<T>()] : [];
        }

        return Parent.Values?.Select(ConvertValue<T>).ToArray();
    }

    // INpOnRowWrapper implementation
    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper()
    {
        return Result;
    }

    // INpOnTableWrapper implementation
    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers
    {
        get
        {
            if (Parent.IsSingle)
            {
                return Parent.SingleValue != null
                    ? new Dictionary<int, INpOnRowWrapper?> { { 0, this } }
                    : new Dictionary<int, INpOnRowWrapper?>();
            }

            return Parent.Values?.Select((value, index) => new { value, index })
                .ToDictionary(
                    item => item.index,
                    item => (INpOnRowWrapper?)new ElasticSearchWrapperResult(new ElasticSearchContainer(item.value))
                ) ?? new Dictionary<int, INpOnRowWrapper?>();
        }
    }

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotImplementedException("Collection wrapper is not supported for ElasticSearch results yet.");
}