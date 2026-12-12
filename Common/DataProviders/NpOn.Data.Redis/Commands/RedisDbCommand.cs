using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Common.Extensions.NpOn.BaseDbFactory.Broadcasts;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using StackExchange.Redis;

namespace Common.Infrastructures.NpOn.RedisExtCm.Commands;

public sealed record RedisFilterCriterion(
    string FieldName,
    string? StringValue,
    int[]? IntArrayValue,
    bool IsNull,
    bool IsNegated = false);

public partial class RedisDbCommand : NpOnDbCommand
{
    [GeneratedRegex(@"(?<![A-Za-z0-9_])[@$]([A-Za-z0-9_]+)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineParamTokenRegex();

    private readonly EDb _dbType = EDb.Redis;
    public ERedisCommand CommandTypeTypeType { get; }
    public string Key { get; private set; } = string.Empty;
    public RedisValue Value { get; }
    public RedisValue[]? Values { get; }
    public RedisKey[]? Keys { get; }
    public KeyValuePair<RedisKey, RedisValue>[]? KeyValues { get; }
    public HashEntry[]? HashEntries { get; }
    public TimeSpan? Expiry { get; }
    public When WhenCondition { get; private set; } = When.Always;
    public CommandFlags[] CommandFlagsUse { get; private set; } = [CommandFlags.None];

    // Composite / multi-op / hash-lookup properties
    public IReadOnlyList<RedisDbCommand>? BatchCommands { get; private set; }
    public string[]? RefKeys { get; private set; }
    public string TargetPrefix { get; private set; } = string.Empty;
    public IReadOnlyList<RedisFilterCriterion>? FilterCriteria { get; private set; }
    public int Offset { get; private set; }
    public int Limit { get; private set; }
    public bool IsSkipped { get; private set; }

    public bool IsReadCommand => CommandTypeTypeType is
        ERedisCommand.Get or ERedisCommand.GetMany or ERedisCommand.SetMembers or ERedisCommand.HashGetAll
        or ERedisCommand.HashGetMany or ERedisCommand.RefHashGetAll or ERedisCommand.SetHashGetAll;

    public override EDbAccessMode AccessMode
    {
        get
        {
            if (CommandTypeTypeType == ERedisCommand.Batch && BatchCommands != null)
            {
                bool allReads = true;
                for (int i = 0; i < BatchCommands.Count; i++)
                {
                    if (!BatchCommands[i].IsSkipped && BatchCommands[i].AccessMode != EDbAccessMode.Read)
                    {
                        allReads = false;
                        break;
                    }
                }
                return allReads && base.AccessMode != EDbAccessMode.Write
                    ? EDbAccessMode.Read
                    : EDbAccessMode.Write;
            }

            if (IsReadCommand)
            {
                return base.AccessMode == EDbAccessMode.Write
                    ? EDbAccessMode.Write
                    : EDbAccessMode.Read;
            }

            return EDbAccessMode.Write;
        }
    }

    /// <summary>
    /// Configures explicit StackExchange.Redis <see cref="CommandFlags"/> for this command.
    /// </summary>
    public RedisDbCommand WithCommandFlags(params CommandFlags[] flags)
    {
        if (flags is { Length: > 0 })
            CommandFlagsUse = flags;
        return this;
    }

    // Pub/Sub properties
    public RedisChannel Channel { get; } // struct RedisChannelOption = 0 default 
    public Action<RedisChannel, RedisValue>? SubscribeHandler { get; }

    // to custom 
    public RedisDbCommand(string commandText, TimeSpan? expiry = null)
        : base(EDb.Redis, commandText)
    {
        CommandTypeTypeType = ERedisCommand.Customize;
        Key = commandText ?? string.Empty;
        Expiry = expiry;
    }

    public RedisDbCommand(string key, ERedisCommand commandType, RedisValue value = default, TimeSpan? expiry = null) :
        base(EDb.Redis, $"{commandType} {key}")
    {
        CommandTypeTypeType = commandType;
        Key = key;
        Value = value;
        Expiry = expiry;
    }

    // SetAdd / SetRemove with multiple members
    public RedisDbCommand(string key, ERedisCommand commandType, RedisValue[] values) :
        base(EDb.Redis, $"{commandType} {key}")
    {
        CommandTypeTypeType = commandType;
        Key = key;
        Values = values;
    }

    // HashSet
    public RedisDbCommand(string key, HashEntry[] hashEntries, TimeSpan? expiry = null) :
        base(EDb.Redis, $"{ERedisCommand.HashSet} {key}")
    {
        CommandTypeTypeType = ERedisCommand.HashSet;
        Key = key;
        HashEntries = hashEntries;
        Expiry = expiry;
    }

    // get/delete many
    public RedisDbCommand(ERedisCommand commandType, RedisKey[] keys) : base(EDb.Redis,
        $"{commandType} {keys.Select(x => x.AsDefaultString()).AsArrayJoin()}")
    {
        CommandTypeTypeType = commandType;
        Keys = keys;
    }

    // Constructor for SetMany
    public RedisDbCommand(KeyValuePair<RedisKey, RedisValue>[] keyValues, TimeSpan? expiry = null) : base(EDb.Redis,
        $"{ERedisCommand.SetMany} {keyValues.Select(x => x.Key.AsDefaultString()).AsArrayJoin()}")
    {
        CommandTypeTypeType = ERedisCommand.SetMany;
        Expiry = expiry;
        KeyValues = keyValues;
    }


    // Constructor for Publish
    public RedisDbCommand(RedisChannel channel, string? message = null) : base(EDb.Redis,
        $"{ERedisCommand.Publish} {channel}")
    {
        CommandTypeTypeType = ERedisCommand.Publish;
        Channel = channel;
        Value = message ?? string.Empty;
    }

    // Constructor for Subscribe
    public RedisDbCommand(RedisChannel channel, Action<RedisChannel, RedisValue> handler) : base(EDb.Redis,
        $"{ERedisCommand.Subscribe} {channel}")
    {
        CommandTypeTypeType = ERedisCommand.Subscribe;
        Channel = channel;
        SubscribeHandler = handler;
    }

    public RedisDbCommand(BaseBroadcastMessage message) : base(EDb.Redis,
        $"{ERedisCommand.Subscribe} {message.Channel}")
    {
        CommandTypeTypeType = ERedisCommand.Subscribe;
        Channel = RedisChannel.Literal(message.Channel);
        Value = message.Message;
    }

    // Constructor for Unsubscribe
    public RedisDbCommand(RedisChannel channel) : base(EDb.Redis,
        $"{ERedisCommand.Unsubscribe} {channel}")
    {
        CommandTypeTypeType = ERedisCommand.Unsubscribe;
        Channel = channel;
    }

    // Composite command constructor
    private RedisDbCommand(ERedisCommand commandType, string commandDescription)
        : base(EDb.Redis, commandDescription)
    {
        CommandTypeTypeType = commandType;
    }

    /// <summary>
    /// Parses a JSON command descriptor from <see cref="NpOnDbExecuteCommand"/> into a typed <see cref="RedisDbCommand"/>.
    /// </summary>
    public static RedisDbCommand FromExecuteCommand(NpOnDbExecuteCommand executeCommand)
    {
        ArgumentNullException.ThrowIfNull(executeCommand);

        var paramMap = BuildParameterMap(executeCommand.Parameters);
        string rawText = executeCommand.CommandText?.Trim() ?? string.Empty;
        if (!rawText.StartsWith('{'))
        {
            var customCmd = new RedisDbCommand(rawText);
            customCmd.WithQueryAccessMode(executeCommand.AccessMode);
            return customCmd;
        }

        JsonObject rootObj = JsonNode.Parse(rawText) as JsonObject
            ?? throw new ArgumentException("Invalid Redis JSON command descriptor.", nameof(executeCommand));

        return ParseJsonObject(rootObj, paramMap, executeCommand.AccessMode);
    }

    private static RedisDbCommand ParseJsonObject(
        JsonObject rootObj,
        IReadOnlyDictionary<string, object?> paramMap,
        EQueryAccessMode accessMode)
    {
        if (rootObj.TryGetPropertyValue("ops", out JsonNode? opsNode) && opsNode is JsonArray opsArr)
        {
            var subCommands = new List<RedisDbCommand>(opsArr.Count);
            foreach (JsonNode? item in opsArr)
            {
                if (item is JsonObject subObj)
                {
                    subCommands.Add(ParseJsonObject(subObj, paramMap, accessMode));
                }
            }

            var batchCmd = new RedisDbCommand(ERedisCommand.Batch, $"Batch[{subCommands.Count}]")
            {
                BatchCommands = subCommands
            };
            batchCmd.WithQueryAccessMode(accessMode);
            return batchCmd;
        }

        string op = rootObj.TryGetPropertyValue("op", out JsonNode? opNode)
            ? (opNode?.GetValue<string>()?.Trim() ?? string.Empty)
            : string.Empty;

        // Optional conditional execution guard ("when": "@optional_param" or "whenNotEmpty": "@optional_param")
        if (ShouldSkipByGuard(rootObj, paramMap))
        {
            var skippedCmd = new RedisDbCommand(ERedisCommand.Customize, $"Skip({op})")
            {
                IsSkipped = true
            };
            skippedCmd.WithQueryAccessMode(accessMode);
            return skippedCmd;
        }

        string key = ResolveStringValue(rootObj, "key", paramMap, out bool keyHasEmptyPlaceholder) ?? string.Empty;
        string keyPrefix = ResolveStringValue(rootObj, "prefix", paramMap)
                           ?? ResolveStringValue(rootObj, "keyPrefix", paramMap)
                           ?? string.Empty;
        TimeSpan? expiry = TryReadInt(rootObj, "ttlSeconds", paramMap) is > 0 and int ttl
            ? TimeSpan.FromSeconds(ttl)
            : null;

        bool skipIfEmptyKey = rootObj.TryGetPropertyValue("skipIfEmpty", out JsonNode? skipNode)
                              && skipNode is JsonValue sjv
                              && sjv.TryGetValue<bool>(out bool skipFlag)
                              && skipFlag;
        if (skipIfEmptyKey && (string.IsNullOrWhiteSpace(key) || keyHasEmptyPlaceholder))
        {
            var skippedCmd = new RedisDbCommand(ERedisCommand.Customize, $"SkipEmptyKey({op})")
            {
                IsSkipped = true
            };
            skippedCmd.WithQueryAccessMode(accessMode);
            return skippedCmd;
        }

        RedisDbCommand cmd;
        switch (op.ToLowerInvariant())
        {
            case "set":
                cmd = new RedisDbCommand(
                    key,
                    ERedisCommand.Set,
                    ResolveRedisPayloadValue(rootObj, "value", paramMap),
                    expiry);
                break;

            case "get":
                cmd = new RedisDbCommand(key, ERedisCommand.Get);
                break;

            case "mget":
            {
                string keysProp = rootObj.ContainsKey("keys") ? "keys" : "ids";
                cmd = new RedisDbCommand(
                    ERedisCommand.GetMany,
                    ResolveRedisKeys(rootObj, keysProp, keyPrefix, paramMap));
                break;
            }

            case "del":
            case "delete":
                cmd = rootObj.ContainsKey("keys")
                    ? new RedisDbCommand(ERedisCommand.DeleteMany, ResolveRedisKeys(rootObj, "keys", keyPrefix, paramMap))
                    : new RedisDbCommand(key, ERedisCommand.Delete);
                break;

            case "sadd":
                cmd = new RedisDbCommand(
                    key,
                    ERedisCommand.SetAdd,
                    ResolveRedisMembers(rootObj, paramMap));
                break;

            case "srem":
                cmd = new RedisDbCommand(
                    key,
                    ERedisCommand.SetRemove,
                    ResolveRedisMembers(rootObj, paramMap));
                break;

            case "smembers":
                cmd = new RedisDbCommand(key, ERedisCommand.SetMembers);
                break;

            case "hset":
                cmd = new RedisDbCommand(
                    key,
                    ResolveHashEntries(rootObj, paramMap),
                    expiry);
                break;

            case "hgetall":
                cmd = new RedisDbCommand(key, ERedisCommand.HashGetAll);
                break;

            case "mget_hashes":
            {
                string keysProp = rootObj.ContainsKey("keys") ? "keys" : "ids";
                cmd = new RedisDbCommand(
                    ERedisCommand.HashGetMany,
                    ResolveRedisKeys(rootObj, keysProp, keyPrefix, paramMap));
                break;
            }

            case "ref_hgetall":
            {
                string targetPrefix = ResolveStringValue(rootObj, "targetPrefix", paramMap)
                                      ?? keyPrefix;
                cmd = new RedisDbCommand(ERedisCommand.RefHashGetAll, $"{ERedisCommand.RefHashGetAll} {targetPrefix}")
                {
                    RefKeys = ResolveRefKeys(rootObj, paramMap),
                    TargetPrefix = targetPrefix,
                    FilterCriteria = ResolveFilterCriteria(rootObj, paramMap)
                };
                break;
            }

            case "set_hgetall":
            {
                string setKey = ResolveStringValue(rootObj, "setKey", paramMap) ?? key;
                string targetPrefix = ResolveStringValue(rootObj, "targetPrefix", paramMap)
                                      ?? keyPrefix;
                int limit = TryReadInt(rootObj, "limit", paramMap) ?? 0;
                int? pageIndex = TryReadInt(rootObj, "pageIndex", paramMap);
                int offset = pageIndex.HasValue
                    ? Math.Max(0, pageIndex.Value) * Math.Max(1, limit > 0 ? limit : 50)
                    : Math.Max(0, TryReadInt(rootObj, "offset", paramMap) ?? 0);

                cmd = new RedisDbCommand(ERedisCommand.SetHashGetAll, $"{ERedisCommand.SetHashGetAll} {setKey}")
                {
                    Key = setKey,
                    TargetPrefix = targetPrefix,
                    FilterCriteria = ResolveFilterCriteria(rootObj, paramMap),
                    Offset = offset,
                    Limit = limit
                };
                break;
            }

            default:
                throw new NotSupportedException($"Unsupported Redis descriptor op '{op}'.");
        }

        cmd.WithQueryAccessMode(accessMode);
        return cmd;
    }

    private static bool ShouldSkipByGuard(JsonObject rootObj, IReadOnlyDictionary<string, object?> paramMap)
    {
        string? guardProp = rootObj.ContainsKey("when")
            ? "when"
            : rootObj.ContainsKey("whenNotEmpty")
                ? "whenNotEmpty"
                : null;
        if (guardProp == null)
            return false;

        string? guardVal = ResolveStringValue(rootObj, guardProp, paramMap);
        return string.IsNullOrWhiteSpace(guardVal);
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
        => ResolveStringValue(root, propName, paramMap, out _);

    private static string? ResolveStringValue(
        JsonObject root,
        string propName,
        IReadOnlyDictionary<string, object?> paramMap,
        out bool hasEmptyPlaceholder)
    {
        hasEmptyPlaceholder = false;
        if (!root.TryGetPropertyValue(propName, out JsonNode? node) || node == null)
            return null;

        JsonNode? sub = SubstituteJsonParameters(node, paramMap, out hasEmptyPlaceholder);
        if (sub == null) return null;
        if (sub is JsonValue jv && jv.TryGetValue<string>(out string? s))
            return s;
        return sub.ToJsonString();
    }

    private static RedisValue ResolveRedisPayloadValue(JsonObject root, string propName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propName, out JsonNode? node) || node == null)
            return RedisValue.Null;

        JsonNode? sub = SubstituteJsonParameters(node, paramMap);
        if (sub == null) return RedisValue.Null;
        if (sub is JsonValue jv && jv.TryGetValue<string>(out string? s))
            return s;
        return sub.ToJsonString();
    }

    private static RedisKey[] ResolveRedisKeys(
        JsonObject root,
        string propName,
        string keyPrefix,
        IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propName, out JsonNode? node) || node == null)
            return [];

        JsonNode? sub = SubstituteJsonParameters(node, paramMap);
        if (sub is JsonArray arr)
        {
            var keys = new List<RedisKey>(arr.Count);
            foreach (var item in arr)
            {
                if (item == null) continue;
                string raw = item is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : item.ToJsonString();
                if (!string.IsNullOrEmpty(raw))
                {
                    string fullKey = string.IsNullOrEmpty(keyPrefix) || raw.StartsWith(keyPrefix, StringComparison.Ordinal)
                        ? raw
                        : string.Concat(keyPrefix, raw);
                    keys.Add(fullKey);
                }
            }
            return keys.ToArray();
        }

        if (sub is JsonValue singleVal && singleVal.TryGetValue<string>(out string? singleStr) && !string.IsNullOrEmpty(singleStr))
        {
            ReadOnlySpan<char> trimmed = singleStr.AsSpan().TrimStart();
            if (trimmed.StartsWith('['))
            {
                try
                {
                    if (JsonNode.Parse(singleStr) is JsonArray parsedArr)
                    {
                        var keys = new List<RedisKey>(parsedArr.Count);
                        foreach (var item in parsedArr)
                        {
                            if (item == null) continue;
                            string raw = item is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : item.ToJsonString();
                            if (!string.IsNullOrEmpty(raw))
                            {
                                string fullKey = string.IsNullOrEmpty(keyPrefix) || raw.StartsWith(keyPrefix, StringComparison.Ordinal)
                                    ? raw
                                    : string.Concat(keyPrefix, raw);
                                keys.Add(fullKey);
                            }
                        }
                        return keys.ToArray();
                    }
                }
                catch
                {
                    // Treat as literal single key below
                }
            }

            string singleKey = string.IsNullOrEmpty(keyPrefix) || singleStr.StartsWith(keyPrefix, StringComparison.Ordinal)
                ? singleStr
                : string.Concat(keyPrefix, singleStr);
            return [singleKey];
        }

        return [];
    }

    private static RedisValue[] ResolveRedisMembers(JsonObject root, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (root.TryGetPropertyValue("members", out JsonNode? membersNode) && membersNode != null)
        {
            JsonNode? sub = SubstituteJsonParameters(membersNode, paramMap);
            if (sub is JsonArray arr)
            {
                var list = new List<RedisValue>(arr.Count);
                foreach (var item in arr)
                {
                    if (item == null) continue;
                    string s = item is JsonValue jv && jv.TryGetValue<string>(out string? str) ? str : item.ToJsonString();
                    list.Add(s);
                }
                return list.ToArray();
            }
        }

        if (root.TryGetPropertyValue("member", out JsonNode? memberNode) && memberNode != null)
        {
            JsonNode? sub = SubstituteJsonParameters(memberNode, paramMap);
            if (sub == null) return [];
            if (sub is JsonArray arr)
            {
                var list = new List<RedisValue>(arr.Count);
                foreach (var item in arr)
                {
                    if (item == null) continue;
                    string s = item is JsonValue jv && jv.TryGetValue<string>(out string? str) ? str : item.ToJsonString();
                    list.Add(s);
                }
                return list.ToArray();
            }
            string single = sub is JsonValue sjv && sjv.TryGetValue<string>(out string? sStr) ? sStr : sub.ToJsonString();
            return [single];
        }

        return [];
    }

    private static HashEntry[] ResolveHashEntries(JsonObject root, IReadOnlyDictionary<string, object?> paramMap)
    {
        JsonNode? fieldsNode = null;
        if (root.TryGetPropertyValue("fields", out JsonNode? explicitFields) && explicitFields != null)
        {
            fieldsNode = explicitFields;
        }
        else if (root.TryGetPropertyValue("value", out JsonNode? valueObj) && valueObj is JsonObject)
        {
            fieldsNode = valueObj;
        }

        if (fieldsNode != null)
        {
            JsonNode? sub = SubstituteJsonParameters(fieldsNode, paramMap);
            if (sub is JsonObject obj)
            {
                var entries = new List<HashEntry>(obj.Count);
                foreach (var kvp in obj)
                {
                    RedisValue rv = kvp.Value switch
                    {
                        null => RedisValue.Null,
                        JsonValue jv when jv.TryGetValue<string>(out string? s) => s,
                        _ => kvp.Value.ToJsonString()
                    };
                    entries.Add(new HashEntry(kvp.Key, rv));
                }
                return entries.ToArray();
            }
        }

        string? field = ResolveStringValue(root, "field", paramMap);
        if (!string.IsNullOrWhiteSpace(field))
        {
            RedisValue val = ResolveRedisPayloadValue(root, "value", paramMap);
            return [new HashEntry(field, val)];
        }

        return [];
    }

    private static string[] ResolveRefKeys(JsonObject root, IReadOnlyDictionary<string, object?> paramMap)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void TryAddTemplate(JsonNode? node)
        {
            if (node == null) return;
            JsonNode? sub = SubstituteJsonParameters(node, paramMap, out bool hasEmptyPlaceholder);
            if (hasEmptyPlaceholder || sub == null) return;
            string? resolved = sub is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : sub.ToJsonString();
            if (!string.IsNullOrWhiteSpace(resolved) && seen.Add(resolved))
                keys.Add(resolved);
        }

        if (root.TryGetPropertyValue("refKeys", out JsonNode? refKeysNode) && refKeysNode is JsonArray arr)
        {
            foreach (var item in arr)
                TryAddTemplate(item);
        }
        else if (root.TryGetPropertyValue("refKey", out JsonNode? singleRef))
        {
            TryAddTemplate(singleRef);
        }

        return keys.ToArray();
    }

    private static IReadOnlyList<RedisFilterCriterion> ResolveFilterCriteria(
        JsonObject root,
        IReadOnlyDictionary<string, object?> paramMap)
    {
        var criteria = new List<RedisFilterCriterion>();

        void AppendFromObject(JsonNode? filterNode, bool isNegated)
        {
            if (filterNode is not JsonObject rawObj) return;
            JsonNode? sub = SubstituteJsonParameters(rawObj, paramMap);
            if (sub is not JsonObject obj) return;

            foreach (var kvp in obj)
            {
                if (string.IsNullOrWhiteSpace(kvp.Key)) continue;
                if (kvp.Value == null)
                {
                    criteria.Add(new RedisFilterCriterion(kvp.Key, null, null, IsNull: true, IsNegated: isNegated));
                    continue;
                }

                if (kvp.Value is JsonArray arr)
                {
                    var ints = new List<int>(arr.Count);
                    foreach (var el in arr)
                    {
                        if (el is JsonValue ejv)
                        {
                            if (ejv.TryGetValue<int>(out int iv)) ints.Add(iv);
                            else if (ejv.TryGetValue<long>(out long lv)) ints.Add((int)lv);
                            else if (ejv.TryGetValue<string>(out string? sv) && int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pv)) ints.Add(pv);
                        }
                    }
                    criteria.Add(new RedisFilterCriterion(kvp.Key, null, ints.ToArray(), IsNull: false, IsNegated: isNegated));
                    continue;
                }

                string? strVal = kvp.Value is JsonValue jv && jv.TryGetValue<string>(out string? s)
                    ? s
                    : kvp.Value.ToJsonString();
                criteria.Add(new RedisFilterCriterion(kvp.Key, strVal, null, IsNull: strVal == null, IsNegated: isNegated));
            }
        }

        if (root.TryGetPropertyValue("filter", out JsonNode? filterNode))
            AppendFromObject(filterNode, isNegated: false);

        if (root.TryGetPropertyValue("exclude", out JsonNode? excludeNode))
            AppendFromObject(excludeNode, isNegated: true);

        return criteria;
    }

    private static int? TryReadInt(JsonObject root, string propertyName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propertyName, out JsonNode? node) || node == null)
            return null;

        JsonNode? sub = SubstituteJsonParameters(node, paramMap);
        if (sub is JsonValue jv)
        {
            if (jv.TryGetValue<int>(out int i)) return i;
            if (jv.TryGetValue<long>(out long l)) return (int)l;
            if (jv.TryGetValue<string>(out string? s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p))
                return p;
        }
        return null;
    }

    private static JsonNode? SubstituteJsonParameters(JsonNode? node, IReadOnlyDictionary<string, object?> paramMap)
        => SubstituteJsonParameters(node, paramMap, out _);

    private static JsonNode? SubstituteJsonParameters(
        JsonNode? node,
        IReadOnlyDictionary<string, object?> paramMap,
        out bool hasEmptyPlaceholder)
    {
        hasEmptyPlaceholder = false;
        if (node == null) return null;

        if (node is JsonObject obj)
        {
            var copy = new JsonObject();
            foreach (var kvp in obj)
            {
                copy[kvp.Key] = SubstituteJsonParameters(kvp.Value, paramMap, out bool childEmpty);
                if (childEmpty) hasEmptyPlaceholder = true;
            }
            return copy;
        }

        if (node is JsonArray arr)
        {
            var copy = new JsonArray();
            foreach (var item in arr)
            {
                copy.Add(SubstituteJsonParameters(item, paramMap, out bool childEmpty));
                if (childEmpty) hasEmptyPlaceholder = true;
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
                    if (paramValue == null || paramValue is DBNull || (paramValue is string ps && string.IsNullOrWhiteSpace(ps)))
                        hasEmptyPlaceholder = true;
                    return ToJsonNode(paramValue);
                }

                // Pure single-token placeholder (e.g. "@keyword") omitted from paramMap -> treat as null
                if (InlineParamTokenRegex().Match(strVal) is { Success: true } m && m.Length == strVal.Length)
                {
                    hasEmptyPlaceholder = true;
                    return null;
                }
            }

            if ((strVal.Contains('@') || strVal.Contains('$')) && paramMap.Count > 0)
            {
                bool missingOrEmpty = false;
                string replaced = InlineParamTokenRegex().Replace(strVal, match =>
                {
                    string key = match.Groups[1].Value;
                    if (!paramMap.TryGetValue(key, out object? paramVal))
                    {
                        missingOrEmpty = true;
                        return string.Empty;
                    }

                    string formatted = FormatInvariantString(paramVal);
                    if (string.IsNullOrWhiteSpace(formatted))
                        missingOrEmpty = true;
                    return formatted;
                });

                hasEmptyPlaceholder = missingOrEmpty;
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
