using System.Collections.Concurrent;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using MySqlConnector;

namespace Common.Infrastructures.NpOn.MySqlExtCm.Results;

public static class MySqlUtils
{
    private static readonly ConcurrentDictionary<Type, MySqlDbType> TypeToMySqlDbTypeCache = new();
    private static readonly ConcurrentDictionary<MySqlDbType, DbType> MySqlDbTypeToDbTypeCache = new();

    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    static MySqlUtils()
    {
        TypeToMySqlDbTypeCache[typeof(int)] = MySqlDbType.Int32;
        TypeToMySqlDbTypeCache[typeof(long)] = MySqlDbType.Int64;
        TypeToMySqlDbTypeCache[typeof(short)] = MySqlDbType.Int16;
        TypeToMySqlDbTypeCache[typeof(sbyte)] = MySqlDbType.Byte;
        TypeToMySqlDbTypeCache[typeof(byte)] = MySqlDbType.UByte;
        TypeToMySqlDbTypeCache[typeof(ushort)] = MySqlDbType.UInt16;
        TypeToMySqlDbTypeCache[typeof(uint)] = MySqlDbType.UInt32;
        TypeToMySqlDbTypeCache[typeof(ulong)] = MySqlDbType.UInt64;
        TypeToMySqlDbTypeCache[typeof(bool)] = MySqlDbType.Bool;
        TypeToMySqlDbTypeCache[typeof(float)] = MySqlDbType.Float;
        TypeToMySqlDbTypeCache[typeof(double)] = MySqlDbType.Double;
        TypeToMySqlDbTypeCache[typeof(decimal)] = MySqlDbType.Decimal;
        TypeToMySqlDbTypeCache[typeof(string)] = MySqlDbType.VarChar;
        TypeToMySqlDbTypeCache[typeof(char)] = MySqlDbType.VarChar;
        TypeToMySqlDbTypeCache[typeof(Guid)] = MySqlDbType.Guid;
        TypeToMySqlDbTypeCache[typeof(byte[])] = MySqlDbType.Blob;
        TypeToMySqlDbTypeCache[typeof(DateTime)] = MySqlDbType.Timestamp;
        TypeToMySqlDbTypeCache[typeof(DateTimeOffset)] = MySqlDbType.DateTime;
        TypeToMySqlDbTypeCache[typeof(DateOnly)] = MySqlDbType.Date;
        TypeToMySqlDbTypeCache[typeof(TimeOnly)] = MySqlDbType.Time;
        TypeToMySqlDbTypeCache[typeof(TimeSpan)] = MySqlDbType.Time;
    }

    public static object? NormalizeMySqlValue(this object? value)
    {
        if (value == DBNull.Value) return null;
        return value;
    }

    public static (object? Value, MySqlDbType DbType) NormalizeForMySqlConnector(object? raw)
    {
        if (raw == null || raw == DBNull.Value)
            return (DBNull.Value, MySqlDbType.Null);

        if (raw is DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Unspecified)
                return (DateTime.SpecifyKind(dt, DateTimeKind.Utc), MySqlDbType.Timestamp);
            if (dt.Kind == DateTimeKind.Local)
                return (dt.ToUniversalTime(), MySqlDbType.Timestamp);
            return (dt, MySqlDbType.Timestamp);
        }

        if (raw is DateTimeOffset dto)
            return (dto.UtcDateTime, MySqlDbType.DateTime);

        if (raw is DateOnly dOnly)
            return (dOnly, MySqlDbType.Date);

        if (raw is TimeOnly tOnly)
            return (tOnly, MySqlDbType.Time);

        if (raw is TimeSpan ts)
            return (ts, MySqlDbType.Time);

        var type = raw.GetType();

        if (TypeToMySqlDbTypeCache.TryGetValue(type, out var cachedDbType))
            return (raw, cachedDbType);

        if (type.IsEnum)
        {
            var underlyingType = Enum.GetUnderlyingType(type);
            var underlyingVal = Convert.ChangeType(raw, underlyingType);
            var enumDbType = TypeToMySqlDbTypeCache.TryGetValue(underlyingType, out var mapped)
                ? mapped
                : MySqlDbType.Int32;
            return (underlyingVal, enumDbType);
        }

        if (raw is not string && !type.IsValueType)
        {
            try
            {
                var jsonString = JsonSerializer.Serialize(raw, DefaultJsonOptions);
                return (jsonString, MySqlDbType.JSON);
            }
            catch
            {
                return (raw, MySqlDbType.VarChar);
            }
        }

        return (raw, MySqlDbType.VarChar);
    }

    public static object? ConvertStringToMySqlConnectorType(object? value, MySqlDbType mysqlDbType)
    {
        if (value == null || value == DBNull.Value) return DBNull.Value;

        if (value.GetType().IsEnum)
        {
            return Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()));
        }

        if (value is not string && value is not byte[] && mysqlDbType == MySqlDbType.JSON)
        {
            return JsonSerializer.Serialize(value, DefaultJsonOptions);
        }

        if (value is not string && value is not byte[] && !value.GetType().IsValueType &&
            mysqlDbType is MySqlDbType.Text or MySqlDbType.MediumText or MySqlDbType.LongText or MySqlDbType.TinyText)
        {
            return JsonSerializer.Serialize(value, DefaultJsonOptions);
        }

        if (value is not string stringValue)
            return value;

        if (mysqlDbType is MySqlDbType.VarChar or MySqlDbType.String or MySqlDbType.JSON or MySqlDbType.Text)
            return value;

        if (!MySqlDbTypeToDbTypeCache.TryGetValue(mysqlDbType, out var adoNetType))
        {
            var p = new MySqlParameter { MySqlDbType = mysqlDbType };
            adoNetType = p.DbType;
            MySqlDbTypeToDbTypeCache.TryAdd(mysqlDbType, adoNetType);
        }

        Type targetType = adoNetType switch
        {
            DbType.Guid => typeof(Guid),
            DbType.SByte => typeof(sbyte),
            DbType.Byte => typeof(byte),
            DbType.Int16 => typeof(short),
            DbType.UInt16 => typeof(ushort),
            DbType.Int32 => typeof(int),
            DbType.UInt32 => typeof(uint),
            DbType.Int64 => typeof(long),
            DbType.UInt64 => typeof(ulong),
            DbType.Boolean => typeof(bool),
            DbType.Date => typeof(DateOnly),
            DbType.Time => typeof(TimeOnly),
            DbType.DateTime => typeof(DateTime),
            DbType.DateTimeOffset => typeof(DateTimeOffset),
            DbType.Decimal => typeof(decimal),
            DbType.Double => typeof(double),
            DbType.Single => typeof(float),
            _ => typeof(string)
        };

        try
        {
            if (targetType == typeof(DateOnly) &&
                DateOnly.TryParse(stringValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOnly))
                return dOnly;

            if (targetType == typeof(TimeOnly) &&
                TimeOnly.TryParse(stringValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tOnly))
                return tOnly;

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