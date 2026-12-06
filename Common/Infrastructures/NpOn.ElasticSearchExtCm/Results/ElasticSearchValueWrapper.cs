using System.Text.Json;
using System.Text.Json.Serialization;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;

namespace Common.Infrastructures.NpOn.ElasticSearchExtCm.Results;

public class ElasticSearchValueWrapper : NpOnWrapperResult<ElasticSearchValueContainer, string?>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    public ElasticSearchValueWrapper(ElasticSearchValueContainer? parent)
        : base(parent ?? new ElasticSearchValueContainer(false))
    {
        if (parent is { Status: true })
            SetSuccess();
        else
            SetFail("ElasticSearch operation failed");
    }

    protected override string? CreateResult()
    {
        return Parent.RawJson;
    }

    /// <summary>
    /// Gets the raw object returned from ElasticSearch (if available).
    /// </summary>
    public object? GetRawData() => Parent.RawData;

    /// <summary>
    /// Parses the JSON or RawData result into a model of type T using System.Text.Json with full null safety.
    /// </summary>
    public T? ToModel<T>()
    {
        if (!Status)
            return default;

        if (!string.IsNullOrWhiteSpace(Result))
        {
            try
            {
                return JsonSerializer.Deserialize<T>(Result, JsonOptions);
            }
            catch
            {
                var converted = NpOnTypeConverter.ConvertDbValue(Result, typeof(T));
                return converted is T tVal ? tVal : default;
            }
        }

        if (Parent.RawData == null)
            return default;

        if (Parent.RawData is T typed)
            return typed;

        try
        {
            if (Parent.RawData is JsonElement elem)
                return elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                    ? default
                    : elem.Deserialize<T>(JsonOptions);

            if (Parent.RawData is JsonDocument doc)
                return doc.RootElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                    ? default
                    : doc.RootElement.Deserialize<T>(JsonOptions);

            var converted = NpOnTypeConverter.ConvertDbValue(Parent.RawData, typeof(T));
            return converted is T val ? val : default;
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Parses the JSON or RawData result into a list of models of type T using System.Text.Json with full null safety.
    /// </summary>
    public IEnumerable<T>? ToModels<T>()
    {
        if (!Status)
            return null;

        if (!string.IsNullOrWhiteSpace(Result))
        {
            try
            {
                return JsonSerializer.Deserialize<IEnumerable<T>>(Result, JsonOptions);
            }
            catch
            {
                return null;
            }
        }

        if (Parent.RawData == null)
            return null;

        if (Parent.RawData is IEnumerable<T> typed)
            return typed;

        try
        {
            if (Parent.RawData is JsonElement elem)
                return elem.ValueKind == JsonValueKind.Array
                    ? elem.Deserialize<IEnumerable<T>>(JsonOptions)
                    : null;

            if (Parent.RawData is JsonDocument doc)
                return doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.Deserialize<IEnumerable<T>>(JsonOptions)
                    : null;
        }
        catch
        {
            return null;
        }

        return null;
    }
}
