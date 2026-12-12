using System.Collections.Concurrent;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;

namespace Common.Infrastructures.NpOn.ClickHouseExtCm.Results;

public static class ClickHouseUtils
{
    private static readonly ConcurrentDictionary<Type, EClickHouseDbType> TypeToClickHouseDbTypeCache = new();

    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    static ClickHouseUtils()
    {
        TypeToClickHouseDbTypeCache[typeof(sbyte)] = EClickHouseDbType.Int8;
        TypeToClickHouseDbTypeCache[typeof(short)] = EClickHouseDbType.Int16;
        TypeToClickHouseDbTypeCache[typeof(int)] = EClickHouseDbType.Int32;
        TypeToClickHouseDbTypeCache[typeof(long)] = EClickHouseDbType.Int64;
        TypeToClickHouseDbTypeCache[typeof(byte)] = EClickHouseDbType.UInt8;
        TypeToClickHouseDbTypeCache[typeof(ushort)] = EClickHouseDbType.UInt16;
        TypeToClickHouseDbTypeCache[typeof(uint)] = EClickHouseDbType.UInt32;
        TypeToClickHouseDbTypeCache[typeof(ulong)] = EClickHouseDbType.UInt64;
        TypeToClickHouseDbTypeCache[typeof(float)] = EClickHouseDbType.Float32;
        TypeToClickHouseDbTypeCache[typeof(double)] = EClickHouseDbType.Float64;
        TypeToClickHouseDbTypeCache[typeof(decimal)] = EClickHouseDbType.Decimal;
        TypeToClickHouseDbTypeCache[typeof(bool)] = EClickHouseDbType.Bool;
        TypeToClickHouseDbTypeCache[typeof(string)] = EClickHouseDbType.String;
        TypeToClickHouseDbTypeCache[typeof(char)] = EClickHouseDbType.FixedString;
        TypeToClickHouseDbTypeCache[typeof(Guid)] = EClickHouseDbType.UUID;
        TypeToClickHouseDbTypeCache[typeof(DateTime)] = EClickHouseDbType.DateTime64;
        TypeToClickHouseDbTypeCache[typeof(DateTimeOffset)] = EClickHouseDbType.DateTime64;
        TypeToClickHouseDbTypeCache[typeof(DateOnly)] = EClickHouseDbType.Date32;
        TypeToClickHouseDbTypeCache[typeof(TimeOnly)] = EClickHouseDbType.String;
        TypeToClickHouseDbTypeCache[typeof(TimeSpan)] = EClickHouseDbType.Int64;
        TypeToClickHouseDbTypeCache[typeof(byte[])] = EClickHouseDbType.String;
    }

    public static object? NormalizeClickHouseValue(object? value)
    {
        if (value == DBNull.Value) return null;
        return value;
    }

    public static (object? Value, EClickHouseDbType DbType) NormalizeForClickHouse(object? raw)
    {
        if (raw == null || raw == DBNull.Value)
            return (DBNull.Value, EClickHouseDbType.Unknown);

        if (raw is DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Unspecified)
                return (DateTime.SpecifyKind(dt, DateTimeKind.Utc), EClickHouseDbType.DateTime64);
            if (dt.Kind == DateTimeKind.Local)
                return (dt.ToUniversalTime(), EClickHouseDbType.DateTime64);
            return (dt, EClickHouseDbType.DateTime64);
        }

        if (raw is DateTimeOffset dto)
            return (dto.UtcDateTime, EClickHouseDbType.DateTime64);

        if (raw is DateOnly dOnly)
            return (dOnly, EClickHouseDbType.Date32);

        if (raw is TimeOnly tOnly)
            return (tOnly.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture), EClickHouseDbType.String);

        if (raw is TimeSpan ts)
            return (ts.Ticks, EClickHouseDbType.Int64);

        var type = raw.GetType();

        if (type == typeof(byte[]))
            return (raw, EClickHouseDbType.String);

        if (type.IsArray)
            return (raw, EClickHouseDbType.Array);

        if (TypeToClickHouseDbTypeCache.TryGetValue(type, out var cachedDbType))
            return (raw, cachedDbType);

        if (type.IsEnum)
        {
            var underlyingType = Enum.GetUnderlyingType(type);
            var underlyingVal = Convert.ChangeType(raw, underlyingType);
            var enumDbType = TypeToClickHouseDbTypeCache.TryGetValue(underlyingType, out var mapped)
                ? mapped
                : EClickHouseDbType.Int32;
            return (underlyingVal, enumDbType);
        }

        if (raw is not string && type.IsClass)
        {
            try
            {
                var jsonString = JsonSerializer.Serialize(raw, DefaultJsonOptions);
                return (jsonString, EClickHouseDbType.Object);
            }
            catch
            {
                return (raw, EClickHouseDbType.Unknown);
            }
        }

        return (raw, EClickHouseDbType.Unknown);
    }

    public static DbType GetDbType(Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type) ?? type;
        if (underlyingType.IsEnum)
            return GetDbType(Enum.GetUnderlyingType(underlyingType));

        return Type.GetTypeCode(underlyingType) switch
        {
            TypeCode.Boolean => DbType.Boolean,
            TypeCode.Byte => DbType.Byte,
            TypeCode.SByte => DbType.SByte,
            TypeCode.Int16 => DbType.Int16,
            TypeCode.UInt16 => DbType.UInt16,
            TypeCode.Int32 => DbType.Int32,
            TypeCode.UInt32 => DbType.UInt32,
            TypeCode.Int64 => DbType.Int64,
            TypeCode.UInt64 => DbType.UInt64,
            TypeCode.Single => DbType.Single,
            TypeCode.Double => DbType.Double,
            TypeCode.Decimal => DbType.Decimal,
            TypeCode.DateTime => DbType.DateTime,
            TypeCode.String => DbType.String,
            TypeCode.Char => DbType.StringFixedLength,
            _ => underlyingType switch
            {
                _ when underlyingType == typeof(Guid) => DbType.Guid,
                _ when underlyingType == typeof(DateTimeOffset) => DbType.DateTimeOffset,
                _ when underlyingType == typeof(DateOnly) => DbType.Date,
                _ when underlyingType == typeof(TimeOnly) => DbType.Time,
                _ when underlyingType == typeof(TimeSpan) => DbType.Time,
                _ when underlyingType == typeof(byte[]) => DbType.Binary,
                _ => DbType.Object
            }
        };
    }

    public static object? ConvertToClickHouseType(object? value, EClickHouseDbType? clickHouseType)
    {
        if (value == null || value == DBNull.Value) return DBNull.Value;

        if (value.GetType().IsEnum)
        {
            return Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()));
        }

        if (value is DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Unspecified)
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            if (dt.Kind == DateTimeKind.Local)
                return dt.ToUniversalTime();
            return dt;
        }

        if (value is DateTimeOffset dto && clickHouseType is EClickHouseDbType.DateTime or EClickHouseDbType.DateTime64 or EClickHouseDbType.Date or EClickHouseDbType.Date32)
        {
            return dto.UtcDateTime;
        }

        if (value is not string && value is not byte[] && !value.GetType().IsValueType &&
            clickHouseType is EClickHouseDbType.Object or EClickHouseDbType.String or EClickHouseDbType.FixedString)
        {
            return JsonSerializer.Serialize(value, DefaultJsonOptions);
        }

        if (value is not string stringValue)
            return value;

        if (clickHouseType == null || clickHouseType == EClickHouseDbType.Unknown)
            return value;

        Type targetType = clickHouseType.Value switch
        {
            EClickHouseDbType.Int8 => typeof(sbyte),
            EClickHouseDbType.Int16 => typeof(short),
            EClickHouseDbType.Int32 => typeof(int),
            EClickHouseDbType.Int64 => typeof(long),
            EClickHouseDbType.UInt8 => typeof(byte),
            EClickHouseDbType.UInt16 => typeof(ushort),
            EClickHouseDbType.UInt32 => typeof(uint),
            EClickHouseDbType.UInt64 => typeof(ulong),
            EClickHouseDbType.Float32 => typeof(float),
            EClickHouseDbType.Float64 => typeof(double),
            EClickHouseDbType.Decimal => typeof(decimal),
            EClickHouseDbType.String or EClickHouseDbType.FixedString => typeof(string),
            EClickHouseDbType.Date or EClickHouseDbType.Date32 => typeof(DateOnly),
            EClickHouseDbType.DateTime or EClickHouseDbType.DateTime64 => typeof(DateTime),
            EClickHouseDbType.UUID => typeof(Guid),
            EClickHouseDbType.IPv4 or EClickHouseDbType.IPv6 => typeof(string),
            EClickHouseDbType.Bool => typeof(bool),
            _ => typeof(string)
        };

        try
        {
            if (targetType == typeof(DateOnly))
            {
                if (DateOnly.TryParse(stringValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOnly))
                    return dOnly;
                if (DateTime.TryParse(stringValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtParsed))
                    return DateOnly.FromDateTime(dtParsed);
            }

            if (targetType == typeof(DateTime) &&
                DateTime.TryParse(stringValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDt))
            {
                return parsedDt.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(parsedDt, DateTimeKind.Utc)
                    : parsedDt.ToUniversalTime();
            }

            var converter = TypeDescriptor.GetConverter(targetType);
            return converter.CanConvertFrom(typeof(string))
                ? converter.ConvertFromInvariantString(stringValue)
                : Convert.ChangeType(stringValue, targetType, CultureInfo.InvariantCulture);
        }
        catch
        {
            return value;
        }
    }

    public static object? ConvertDbValue(object? dbVal, Type targetType)
    {
        return NpOnTypeConverter.ConvertDbValue(dbVal, targetType);
    }
}
