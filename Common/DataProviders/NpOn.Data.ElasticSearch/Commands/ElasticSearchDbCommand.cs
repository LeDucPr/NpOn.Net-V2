using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Results;

namespace Common.Infrastructures.NpOn.ElasticSearchExtCm.Commands;

public class ElasticSearchDbCommand : NpOnDbCommand
{
    public EElasticSearchCommand CommandType { get; }
    public string IndexName { get; }

    // Single operations
    public string? Id { get; }
    public object? Document { get; }

    // Batch operations
    public string[]? Ids { get; }
    public IEnumerable<object>? Documents { get; }

    // Search / DeleteByQuery
    public object? Query { get; } // A query object, JsonNode/JsonElement, or string

    // Write options
    public bool RefreshOnWrite { get; private set; }
    public bool DocAsUpsert { get; private set; } = true;

    public override EDbAccessMode AccessMode => CommandType switch
    {
        EElasticSearchCommand.Get or EElasticSearchCommand.GetMany or EElasticSearchCommand.Search =>
            base.AccessMode == EDbAccessMode.Write ? EDbAccessMode.Write : EDbAccessMode.Read,
        _ => EDbAccessMode.Write
    };

    public ElasticSearchDbCommand(EElasticSearchCommand command, string indexName, string? id = null, object? document = null, object? query = null)
        : base(EDb.ElasticSearch, $"{command} {indexName}")
    {
        CommandType = command;
        IndexName = indexName;
        Id = id;
        Document = document;
        Query = query;
    }

    public ElasticSearchDbCommand(EElasticSearchCommand command, string indexName, string[]? ids)
        : base(EDb.ElasticSearch, $"{command} {indexName} {(ids != null ? string.Join(",", ids) : string.Empty)}")
    {
        CommandType = command;
        IndexName = indexName;
        Ids = ids;
    }

    public ElasticSearchDbCommand(EElasticSearchCommand command, string indexName, IEnumerable<object> documents)
        : base(EDb.ElasticSearch, $"{command} {indexName} batch")
    {
        CommandType = command;
        IndexName = indexName;
        Documents = documents;
    }

    public ElasticSearchDbCommand WithRefresh(bool refresh = true)
    {
        RefreshOnWrite = refresh;
        return this;
    }

    public ElasticSearchDbCommand WithDocAsUpsert(bool docAsUpsert = true)
    {
        DocAsUpsert = docAsUpsert;
        return this;
    }

    /// <summary>
    /// Parses a JSON command descriptor from <see cref="NpOnDbExecuteCommand"/> into a typed <see cref="ElasticSearchDbCommand"/>
    /// with safe AST parameter substitution, <c>refresh=wait_for</c> on writes, and <see cref="EQueryAccessMode"/> propagation.
    /// </summary>
    public static ElasticSearchDbCommand FromExecuteCommand(NpOnDbExecuteCommand executeCommand)
    {
        ArgumentNullException.ThrowIfNull(executeCommand);

        var paramMap = BuildParameterMap(executeCommand.Parameters);
        string rawText = executeCommand.CommandText?.Trim() ?? string.Empty;
        if (!rawText.StartsWith('{'))
        {
            throw new ArgumentException("ElasticSearch execute command must be a JSON command descriptor.", nameof(executeCommand));
        }

        JsonObject rootObj = JsonNode.Parse(rawText) as JsonObject
            ?? throw new ArgumentException("Invalid ElasticSearch JSON command descriptor.", nameof(executeCommand));

        string op = rootObj.TryGetPropertyValue("op", out JsonNode? opNode)
            ? (opNode?.GetValue<string>()?.Trim() ?? string.Empty)
            : string.Empty;
        string indexName = rootObj.TryGetPropertyValue("index", out JsonNode? idxNode)
            ? (idxNode?.GetValue<string>()?.Trim() ?? string.Empty)
            : string.Empty;

        if (string.IsNullOrWhiteSpace(indexName))
            throw new ArgumentException("ElasticSearch JSON descriptor requires non-empty 'index'.", nameof(executeCommand));

        string? id = ResolveStringValue(rootObj, "id", paramMap);
        string[]? ids = ResolveStringArray(rootObj, "ids", paramMap);
        bool refresh = !rootObj.TryGetPropertyValue("refresh", out JsonNode? refreshNode)
            || refreshNode == null
            || TryGetBool(refreshNode, paramMap, defaultVal: true);
        bool upsert = !rootObj.TryGetPropertyValue("upsert", out JsonNode? upsertNode)
            || upsertNode == null
            || TryGetBool(upsertNode, paramMap, defaultVal: true);

        JsonNode? docNode = rootObj.TryGetPropertyValue("document", out JsonNode? dNode) && dNode != null
            ? SubstituteJsonParameters(dNode, paramMap)
            : null;

        ElasticSearchDbCommand cmd = op.ToLowerInvariant() switch
        {
            "index" => new ElasticSearchDbCommand(
                    EElasticSearchCommand.Index,
                    indexName,
                    id,
                    docNode != null ? JsonSerializer.Deserialize<JsonElement>(docNode.ToJsonString()) : new { })
                .WithRefresh(refresh),
            "get" => new ElasticSearchDbCommand(
                EElasticSearchCommand.Get,
                indexName,
                id ?? throw new ArgumentException("ElasticSearch 'get' descriptor requires 'id'.")),
            "getmany" => new ElasticSearchDbCommand(
                EElasticSearchCommand.GetMany,
                indexName,
                ids ?? []),
            "update" => new ElasticSearchDbCommand(
                    EElasticSearchCommand.Update,
                    indexName,
                    id ?? throw new ArgumentException("ElasticSearch 'update' descriptor requires 'id'."),
                    docNode != null ? JsonSerializer.Deserialize<JsonElement>(docNode.ToJsonString()) : new { })
                .WithDocAsUpsert(upsert)
                .WithRefresh(refresh),
            "delete" => new ElasticSearchDbCommand(
                    EElasticSearchCommand.Delete,
                    indexName,
                    id ?? throw new ArgumentException("ElasticSearch 'delete' descriptor requires 'id'."))
                .WithRefresh(refresh),
            "deletemany" => new ElasticSearchDbCommand(
                    EElasticSearchCommand.DeleteMany,
                    indexName,
                    ids ?? [])
                .WithRefresh(refresh),
            "deletebyquery" => new ElasticSearchDbCommand(
                    EElasticSearchCommand.DeleteByQuery,
                    indexName,
                    null,
                    null,
                    BuildSearchBodyJson(rootObj, paramMap, includePagingAndSort: false))
                .WithRefresh(refresh),
            "search" => new ElasticSearchDbCommand(
                EElasticSearchCommand.Search,
                indexName,
                null,
                null,
                BuildSearchBodyJson(rootObj, paramMap, includePagingAndSort: true)),
            _ => throw new NotSupportedException($"Unsupported ElasticSearch descriptor op '{op}'.")
        };

        cmd.WithQueryAccessMode(executeCommand.AccessMode);
        return cmd;
    }

    public static ElasticSearchWrapperResult ToTableResult(ElasticSearchValueWrapper? valueWrapper, EElasticSearchCommand commandType)
    {
        if (valueWrapper == null)
        {
            return (ElasticSearchWrapperResult)new ElasticSearchWrapperResult(new ElasticSearchContainer((object?)null))
                .SetFail(EDbError.ElasticSearchResponseIsNull);
        }

        if (!valueWrapper.Status)
        {
            if (valueWrapper.Parent.IsNotFound)
            {
                return new ElasticSearchWrapperResult(new ElasticSearchContainer(Array.Empty<object>()), treatEmptyAsSuccess: true);
            }

            var failed = new ElasticSearchWrapperResult(new ElasticSearchContainer(Array.Empty<object>()), treatEmptyAsSuccess: true);
            if (valueWrapper.LastException != null)
                failed.SetFail(valueWrapper.LastException);
            else
                failed.SetFail(valueWrapper.ErrorMessage ?? "ElasticSearch command failed.");
            return failed;
        }

        if (commandType is EElasticSearchCommand.Index or EElasticSearchCommand.Update
            or EElasticSearchCommand.Delete or EElasticSearchCommand.IndexMany
            or EElasticSearchCommand.DeleteMany or EElasticSearchCommand.DeleteByQuery)
        {
            var ack = JsonSerializer.SerializeToElement(new
            {
                ok = true,
                id = valueWrapper.Parent.RawJson?.Trim('"')
            });
            return new ElasticSearchWrapperResult(new ElasticSearchContainer(ack));
        }

        object? rawData = valueWrapper.Parent.RawData;
        if (rawData == null)
        {
            return new ElasticSearchWrapperResult(new ElasticSearchContainer(Array.Empty<object>()), treatEmptyAsSuccess: true);
        }

        if (commandType == EElasticSearchCommand.Get)
        {
            if (rawData is JsonElement je && je.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return new ElasticSearchWrapperResult(new ElasticSearchContainer(Array.Empty<object>()), treatEmptyAsSuccess: true);
            return new ElasticSearchWrapperResult(new ElasticSearchContainer(rawData));
        }

        if (rawData is IEnumerable<object> objList)
        {
            return new ElasticSearchWrapperResult(new ElasticSearchContainer(objList), treatEmptyAsSuccess: true);
        }

        if (rawData is IEnumerable enumerable and not string)
        {
            var items = new List<object>();
            foreach (var item in enumerable)
            {
                if (item != null) items.Add(item);
            }
            return new ElasticSearchWrapperResult(new ElasticSearchContainer(items), treatEmptyAsSuccess: true);
        }

        return new ElasticSearchWrapperResult(new ElasticSearchContainer(rawData));
    }

    private static string BuildSearchBodyJson(
        JsonObject rootObj,
        IReadOnlyDictionary<string, object?> paramMap,
        bool includePagingAndSort)
    {
        var body = new JsonObject();
        if (rootObj.TryGetPropertyValue("query", out JsonNode? qNode) && qNode != null)
        {
            body["query"] = SubstituteJsonParameters(qNode, paramMap);
        }
        else
        {
            body["query"] = new JsonObject { ["match_all"] = new JsonObject() };
        }

        if (includePagingAndSort)
        {
            if (rootObj.TryGetPropertyValue("size", out JsonNode? sizeNode) && sizeNode != null)
                body["size"] = SubstituteJsonParameters(sizeNode, paramMap);
            if (rootObj.TryGetPropertyValue("from", out JsonNode? fromNode) && fromNode != null)
                body["from"] = SubstituteJsonParameters(fromNode, paramMap);
            if (rootObj.TryGetPropertyValue("sort", out JsonNode? sortNode) && sortNode != null)
                body["sort"] = SubstituteJsonParameters(sortNode, paramMap);
        }

        return body.ToJsonString();
    }

    private static Dictionary<string, object?> BuildParameterMap(IEnumerable<INpOnDbCommandParam>? parameters)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (parameters == null) return map;

        foreach (var p in parameters)
        {
            if (string.IsNullOrWhiteSpace(p.ParamName)) continue;
            map[p.ParamName.TrimStart('@', '$', ':')] = p.ParamValue;
        }
        return map;
    }

    private static string? ResolveStringValue(JsonObject root, string propName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propName, out JsonNode? node) || node == null)
            return null;

        JsonNode? substituted = SubstituteJsonParameters(node, paramMap);
        if (substituted == null) return null;
        if (substituted is JsonValue jv && jv.TryGetValue<string>(out string? s))
            return s;
        return substituted.ToJsonString();
    }

    private static string[]? ResolveStringArray(JsonObject root, string propName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propName, out JsonNode? node) || node == null)
            return null;

        JsonNode? substituted = SubstituteJsonParameters(node, paramMap);
        if (substituted is JsonArray arr)
        {
            var list = new List<string>(arr.Count);
            foreach (var item in arr)
            {
                if (item == null) continue;
                list.Add(item is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : item.ToJsonString());
            }
            return list.ToArray();
        }
        return null;
    }

    private static bool TryGetBool(JsonNode node, IReadOnlyDictionary<string, object?> paramMap, bool defaultVal)
    {
        JsonNode? sub = SubstituteJsonParameters(node, paramMap);
        if (sub is JsonValue jv)
        {
            if (jv.TryGetValue<bool>(out bool b)) return b;
            if (jv.TryGetValue<string>(out string? s) && bool.TryParse(s, out bool parsed)) return parsed;
        }
        return defaultVal;
    }

    private static JsonNode? SubstituteJsonParameters(JsonNode? node, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (node == null) return null;

        if (node is JsonObject obj)
        {
            var copy = new JsonObject();
            foreach (var kvp in obj)
            {
                copy[kvp.Key] = SubstituteJsonParameters(kvp.Value, paramMap);
            }
            return copy;
        }

        if (node is JsonArray arr)
        {
            var copy = new JsonArray();
            foreach (var item in arr)
            {
                copy.Add(SubstituteJsonParameters(item, paramMap));
            }
            return copy;
        }

        if (node is JsonValue val && val.TryGetValue<string>(out string? strVal) && strVal != null)
        {
            if ((strVal.StartsWith('@') || strVal.StartsWith('$')) && strVal.Length > 1)
            {
                string candidateKey = strVal[1..];
                if (paramMap.TryGetValue(candidateKey, out object? paramValue))
                {
                    return ToJsonNode(paramValue);
                }
            }

            if (strVal.Contains('@') && paramMap.Count > 0)
            {
                string replaced = strVal;
                foreach (var kvp in paramMap)
                {
                    string token = "@" + kvp.Key;
                    if (replaced.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        replaced = replaced.Replace(token, FormatInvariantString(kvp.Value), StringComparison.OrdinalIgnoreCase);
                    }
                }
                return JsonValue.Create(replaced);
            }

            return JsonValue.Create(strVal);
        }

        return node.DeepClone();
    }

    private static JsonNode? ToJsonNode(object? value)
    {
        if (value == null || value is DBNull)
            return null;

        return value switch
        {
            JsonNode jn => jn.DeepClone(),
            JsonElement je => JsonNode.Parse(je.GetRawText()),
            Guid g => JsonValue.Create(g.ToString("D")),
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            short sh => JsonValue.Create(sh),
            sbyte sb => JsonValue.Create(sb),
            byte bt => JsonValue.Create(bt),
            double d => JsonValue.Create(d),
            float f => JsonValue.Create(f),
            decimal dec => JsonValue.Create(dec),
            DateTime dt => JsonValue.Create((dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime()).ToString("O", CultureInfo.InvariantCulture)),
            DateTimeOffset dto => JsonValue.Create(dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
            DateOnly dOnly => JsonValue.Create(dOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            TimeOnly tOnly => JsonValue.Create(tOnly.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture)),
            TimeSpan ts => JsonValue.Create(ts.ToString("c", CultureInfo.InvariantCulture)),
            byte[] bytes => JsonValue.Create(Convert.ToBase64String(bytes)),
            Enum e => JsonValue.Create(Convert.ToInt32(e, CultureInfo.InvariantCulture)),
            IEnumerable enumerable => BuildJsonArray(enumerable),
            _ => JsonValue.Create(value.ToString())
        };
    }

    private static JsonArray BuildJsonArray(IEnumerable enumerable)
    {
        var arr = new JsonArray();
        foreach (var item in enumerable)
            arr.Add(ToJsonNode(item));
        return arr;
    }

    private static string FormatInvariantString(object? value) => value switch
    {
        null or DBNull => string.Empty,
        Guid g => g.ToString("D"),
        DateTime dt => (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
            .ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };
}
