using System.Globalization;
using System.Text.Json;
using StackExchange.Redis;

namespace Common.Infrastructures.NpOn.RedisExtCm.Results;

/// <summary>
/// Provides utility and extension methods for working with Redis data types.
/// </summary>
public static class RedisUtils
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Converts a RedisValue to a specified type T (supports primitives, Nullable&lt;T&gt;, Guid, Temporal types, Enums, byte[], and JSON complex types).
    /// </summary>
    public static T? As<T>(this RedisValue value)
    {
        if (!value.HasValue || value.IsNull)
        {
            return default;
        }

        var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

        if (targetType == typeof(string)) return (T)(object)value.ToString();
        if (targetType == typeof(byte[])) return (T)(object)(byte[])value!;

        var str = value.ToString();

        if (targetType == typeof(bool))
        {
            if (bool.TryParse(str, out var b)) return (T)(object)b;
            if (str == "1") return (T)(object)true;
            if (str == "0") return (T)(object)false;
            return default;
        }

        if (targetType == typeof(char))
        {
            return str.Length > 0 ? (T)(object)str[0] : default;
        }

        if (targetType == typeof(byte))
            return byte.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(sbyte))
            return sbyte.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(short))
            return short.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(ushort))
            return ushort.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(int))
            return int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(uint))
            return uint.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(long))
            return long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(ulong))
            return ulong.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(float))
            return float.TryParse(str, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(double))
            return double.TryParse(str, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;
        if (targetType == typeof(decimal))
            return decimal.TryParse(str, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? (T)(object)v : default;

        if (targetType == typeof(Guid))
        {
            if (Guid.TryParse(str, out var g)) return (T)(object)g;
            var rawBytes = (byte[]?)value;
            if (rawBytes is { Length: 16 }) return (T)(object)new Guid(rawBytes);
            return default;
        }

        if (targetType == typeof(DateTime))
        {
            return DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                ? (T)(object)dt
                : default;
        }

        if (targetType == typeof(DateTimeOffset))
        {
            return DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
                ? (T)(object)dto
                : default;
        }

        if (targetType == typeof(DateOnly))
        {
            if (DateOnly.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOnly))
                return (T)(object)dOnly;
            if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
                return (T)(object)DateOnly.FromDateTime(dt);
            return default;
        }

        if (targetType == typeof(TimeOnly))
        {
            if (TimeOnly.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tOnly))
                return (T)(object)tOnly;
            if (TimeSpan.TryParse(str, CultureInfo.InvariantCulture, out var ts))
                return (T)(object)TimeOnly.FromTimeSpan(ts);
            return default;
        }

        if (targetType == typeof(TimeSpan))
        {
            return TimeSpan.TryParse(str, CultureInfo.InvariantCulture, out var ts)
                ? (T)(object)ts
                : default;
        }

        if (targetType.IsEnum)
        {
            if (Enum.TryParse(targetType, str, ignoreCase: true, out var enumVal))
                return (T)enumVal;
            return default;
        }

        // For complex types, arrays, lists, dictionaries: assume JSON string
        try
        {
            return JsonSerializer.Deserialize<T>(str, JsonOptions);
        }
        catch
        {
            return default;
        }
    }
}