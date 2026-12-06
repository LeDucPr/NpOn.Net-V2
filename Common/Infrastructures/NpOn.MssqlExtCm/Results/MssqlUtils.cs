using System.Collections.Concurrent;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Microsoft.Data.SqlClient;

namespace Common.Infrastructures.NpOn.MssqlExtCm.Results;

public static class MssqlUtils
{
    private static readonly ConcurrentDictionary<Type, SqlDbType> TypeToSqlDbTypeCache = new();
    private static readonly ConcurrentDictionary<SqlDbType, DbType> SqlDbTypeToDbTypeCache = new();

    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    static MssqlUtils()
    {
        TypeToSqlDbTypeCache[typeof(int)] = SqlDbType.Int;
        TypeToSqlDbTypeCache[typeof(long)] = SqlDbType.BigInt;
        TypeToSqlDbTypeCache[typeof(short)] = SqlDbType.SmallInt;
        TypeToSqlDbTypeCache[typeof(byte)] = SqlDbType.TinyInt;
        TypeToSqlDbTypeCache[typeof(sbyte)] = SqlDbType.SmallInt;
        TypeToSqlDbTypeCache[typeof(ushort)] = SqlDbType.Int;
        TypeToSqlDbTypeCache[typeof(uint)] = SqlDbType.BigInt;
        TypeToSqlDbTypeCache[typeof(ulong)] = SqlDbType.Decimal;
        TypeToSqlDbTypeCache[typeof(bool)] = SqlDbType.Bit;
        TypeToSqlDbTypeCache[typeof(float)] = SqlDbType.Real;
        TypeToSqlDbTypeCache[typeof(double)] = SqlDbType.Float;
        TypeToSqlDbTypeCache[typeof(decimal)] = SqlDbType.Decimal;
        TypeToSqlDbTypeCache[typeof(string)] = SqlDbType.NVarChar;
        TypeToSqlDbTypeCache[typeof(char)] = SqlDbType.NChar;
        TypeToSqlDbTypeCache[typeof(Guid)] = SqlDbType.UniqueIdentifier;
        TypeToSqlDbTypeCache[typeof(byte[])] = SqlDbType.VarBinary;
        TypeToSqlDbTypeCache[typeof(DateTime)] = SqlDbType.DateTime2;
        TypeToSqlDbTypeCache[typeof(DateTimeOffset)] = SqlDbType.DateTimeOffset;
        TypeToSqlDbTypeCache[typeof(DateOnly)] = SqlDbType.Date;
        TypeToSqlDbTypeCache[typeof(TimeOnly)] = SqlDbType.Time;
        TypeToSqlDbTypeCache[typeof(TimeSpan)] = SqlDbType.Time;
    }

    public static object? NormalizeMssqlValue(object? value)
    {
        if (value == DBNull.Value) return null;
        return value;
    }

    public static (object? Value, SqlDbType SqlType) NormalizeForMssql(object? raw)
    {
        if (raw == null || raw == DBNull.Value)
            return (DBNull.Value, SqlDbType.Variant);

        if (raw is DateTime dt)
            return (dt, SqlDbType.DateTime2);

        if (raw is DateTimeOffset dto)
            return (dto, SqlDbType.DateTimeOffset);

        if (raw is DateOnly dOnly)
            return (dOnly, SqlDbType.Date);

        if (raw is TimeOnly tOnly)
            return (tOnly, SqlDbType.Time);

        if (raw is TimeSpan ts)
            return (ts, SqlDbType.Time);

        if (raw is sbyte sb)
            return ((short)sb, SqlDbType.SmallInt);

        if (raw is ushort us)
            return ((int)us, SqlDbType.Int);

        if (raw is uint ui)
            return ((long)ui, SqlDbType.BigInt);

        if (raw is ulong ul)
            return ((decimal)ul, SqlDbType.Decimal);

        var type = raw.GetType();

        if (TypeToSqlDbTypeCache.TryGetValue(type, out var cachedSqlDbType))
            return (raw, cachedSqlDbType);

        if (type.IsEnum)
        {
            var underlyingType = Enum.GetUnderlyingType(type);
            var underlyingVal = Convert.ChangeType(raw, underlyingType);
            var enumSqlType = TypeToSqlDbTypeCache.TryGetValue(underlyingType, out var mapped)
                ? mapped
                : SqlDbType.Int;
            return (underlyingVal, enumSqlType);
        }

        // Complex objects (Classes, Records, Arrays/Lists other than byte[]) -> JSON in NVarChar
        if (raw is not string && !type.IsValueType)
        {
            try
            {
                var jsonString = JsonSerializer.Serialize(raw, DefaultJsonOptions);
                return (jsonString, SqlDbType.NVarChar);
            }
            catch
            {
                return (raw, SqlDbType.Variant);
            }
        }

        return (raw, SqlDbType.Variant);
    }

    public static object? ConvertStringToMssqlType(object? value, SqlDbType sqlDbType)
    {
        if (value == null || value == DBNull.Value) return DBNull.Value;

        if (value.GetType().IsEnum)
        {
            return Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()));
        }

        if (value is not string && value is not byte[] && !value.GetType().IsValueType &&
            sqlDbType is SqlDbType.NVarChar or SqlDbType.VarChar or SqlDbType.NText or SqlDbType.Text)
        {
            return JsonSerializer.Serialize(value, DefaultJsonOptions);
        }

        if (value is not string stringValue)
            return value;

        if (sqlDbType == SqlDbType.Variant)
            return value;

        if (!SqlDbTypeToDbTypeCache.TryGetValue(sqlDbType, out var dbType))
        {
            var p = new SqlParameter { SqlDbType = sqlDbType };
            dbType = p.DbType;
            SqlDbTypeToDbTypeCache.TryAdd(sqlDbType, dbType);
        }

        if (dbType == DbType.Binary)
        {
            try
            {
                return Convert.FromBase64String(stringValue);
            }
            catch
            {
                return value;
            }
        }

        Type targetType = dbType switch
        {
            DbType.Guid => typeof(Guid),
            DbType.Int16 => typeof(short),
            DbType.Int32 => typeof(int),
            DbType.Int64 => typeof(long),
            DbType.Boolean => typeof(bool),
            DbType.Date => typeof(DateOnly),
            DbType.Time => typeof(TimeOnly),
            DbType.DateTime => typeof(DateTime),
            DbType.DateTime2 => typeof(DateTime),
            DbType.DateTimeOffset => typeof(DateTimeOffset),
            DbType.Decimal => typeof(decimal),
            DbType.Currency => typeof(decimal),
            DbType.Double => typeof(double),
            DbType.Single => typeof(float),
            DbType.Byte => typeof(byte),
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