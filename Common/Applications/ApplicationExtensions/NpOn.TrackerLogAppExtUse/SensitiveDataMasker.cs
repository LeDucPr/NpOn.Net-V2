using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Masks sensitive keys in JSON, query strings, form payloads, and headers, and safely truncates oversized strings.
/// </summary>
public static partial class SensitiveDataMasker
{
    private static readonly string[] SensitiveKeywords =
    [
        "password",
        "pwd",
        "token",
        "secret",
        "authorization",
        "cookie",
        "apikey",
        "jwt",
        "connectionstring"
    ];

    [GeneratedRegex(
        "(\"(?<key>[^\"]*(?:password|pwd|token|secret|authorization|cookie|api[-_]?key|jwt|connection[-_]?string)[^\"]*)\"\\s*:\\s*)(\"(?:\\\\.|[^\"\\\\])*\"|[^,\\}\\]]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JsonSensitiveKeyValueRegex();

    [GeneratedRegex(
        "(?<prefix>(?:^|[?&;\\s])(?<key>[a-z0-9_.-]*(?:password|pwd|token|secret|authorization|cookie|api[-_]?key|jwt|connection[-_]?string)[a-z0-9_.-]*)\\s*=\\s*)(?<val>[^&;\\s]*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex KeyValuePairSensitiveRegex();

    [GeneratedRegex(
        "(?<prefix>\\bBearer\\s+)(?<val>[A-Za-z0-9\\-_\\.=+/]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BearerTokenRegex();

    /// <summary>
    /// Determines whether a field, query parameter, or header name matches any sensitive key pattern.
    /// </summary>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        Span<char> buffer = key.Length <= 128 ? stackalloc char[key.Length] : new char[key.Length];
        int written = 0;
        for (int i = 0; i < key.Length; i++)
        {
            char c = key[i];
            if (c == '-' || c == '_' || char.IsWhiteSpace(c))
            {
                continue;
            }

            buffer[written++] = char.ToLowerInvariant(c);
        }

        ReadOnlySpan<char> normalized = buffer[..written];
        foreach (string keyword in SensitiveKeywords)
        {
            if (normalized.Contains(keyword.AsSpan(), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Masks sensitive keys inside a JSON payload and truncates to the configured maximum length.
    /// </summary>
    public static string MaskJson(string? json, int maxLength = TrackerPipelineConstants.MaxInputPayloadLength)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return string.Empty;
        }

        try
        {
            JsonNode? root = JsonNode.Parse(json);
            if (root != null)
            {
                MaskJsonNode(root);
                return Truncate(root.ToJsonString(), maxLength);
            }
        }
        catch (JsonException)
        {
            // Fall through to regex-based masking when payload is partial or malformed JSON.
        }
        catch
        {
            return Truncate(MaskWithRegex(json), maxLength);
        }

        return Truncate(MaskWithRegex(json), maxLength);
    }

    /// <summary>
    /// Masks sensitive query parameters while preserving structure and truncating oversized queries.
    /// </summary>
    public static string MaskQueryString(string? queryString, int maxLength = TrackerPipelineConstants.MaxInputPayloadLength)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return string.Empty;
        }

        bool hasLeadingQuestion = queryString.StartsWith('?');
        string raw = hasLeadingQuestion ? queryString[1..] : queryString;
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        string[] pairs = raw.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(raw.Length);
        if (hasLeadingQuestion)
        {
            sb.Append('?');
        }

        for (int i = 0; i < pairs.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('&');
            }

            string pair = pairs[i];
            int eqIndex = pair.IndexOf('=');
            if (eqIndex < 0)
            {
                sb.Append(pair);
                continue;
            }

            string rawKey = pair[..eqIndex];
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            if (IsSensitiveKey(rawKey) || IsSensitiveKey(decodedKey))
            {
                sb.Append(rawKey);
                sb.Append('=');
                sb.Append(TrackerPipelineConstants.MaskedValue);
            }
            else
            {
                sb.Append(pair);
            }
        }

        return Truncate(sb.ToString(), maxLength);
    }

    /// <summary>
    /// Masks sensitive header values to "***" and truncates non-sensitive values safely.
    /// </summary>
    public static Dictionary<string, string> MaskHeaders(
        IEnumerable<KeyValuePair<string, string>>? headers,
        int maxValueLength = TrackerPipelineConstants.MaxAttributeValueLength)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headers == null)
        {
            return result;
        }

        foreach (var kvp in headers)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key))
            {
                continue;
            }

            result[kvp.Key] = IsSensitiveKey(kvp.Key)
                ? TrackerPipelineConstants.MaskedValue
                : Truncate(kvp.Value, maxValueLength);
        }

        return result;
    }

    /// <summary>
    /// Masks a request payload according to content type (JSON, form-urlencoded, or generic text).
    /// </summary>
    public static string MaskPayload(
        string? payload,
        string? contentType = null,
        int maxLength = TrackerPipelineConstants.MaxInputPayloadLength)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(contentType) &&
            contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return MaskQueryString(payload, maxLength);
        }

        string trimmed = payload.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return MaskJson(payload, maxLength);
        }

        return Truncate(MaskWithRegex(payload), maxLength);
    }

    /// <summary>
    /// Safely truncates a string to maxLength without throwing on small bounds.
    /// </summary>
    public static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        if (maxLength <= TrackerPipelineConstants.TruncatedSuffix.Length)
        {
            return value[..maxLength];
        }

        int sliceLength = maxLength - TrackerPipelineConstants.TruncatedSuffix.Length;
        return string.Concat(value.AsSpan(0, sliceLength), TrackerPipelineConstants.TruncatedSuffix);
    }

    private static void MaskJsonNode(JsonNode node)
    {
        if (node is JsonObject jsonObj)
        {
            var keys = new List<string>(jsonObj.Count);
            foreach (var kvp in jsonObj)
            {
                keys.Add(kvp.Key);
            }

            foreach (string key in keys)
            {
                if (IsSensitiveKey(key))
                {
                    jsonObj[key] = JsonValue.Create(TrackerPipelineConstants.MaskedValue);
                }
                else if (jsonObj[key] is { } child)
                {
                    MaskJsonNode(child);
                }
            }
        }
        else if (node is JsonArray jsonArray)
        {
            foreach (JsonNode? item in jsonArray)
            {
                if (item != null)
                {
                    MaskJsonNode(item);
                }
            }
        }
    }

    private static string MaskWithRegex(string input)
    {
        string masked = JsonSensitiveKeyValueRegex().Replace(
            input,
            m => $"{m.Groups[1].Value}\"{TrackerPipelineConstants.MaskedValue}\"");
        masked = KeyValuePairSensitiveRegex().Replace(
            masked,
            m => $"{m.Groups["prefix"].Value}{TrackerPipelineConstants.MaskedValue}");
        masked = BearerTokenRegex().Replace(
            masked,
            m => $"{m.Groups["prefix"].Value}{TrackerPipelineConstants.MaskedValue}");
        return masked;
    }
}
