using System.Data;
using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;

namespace Common.Infrastructures.NpOn.SqliteExtCm.Results;

public static class SqliteUtils
{
    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static object? NormalizeSqliteValue(object? value)
    {
        if (value == null || value == DBNull.Value)
            return null;
        return value;
    }

    public static object ConvertToSqliteParameterValue(object? value)
    {
        if (value == null || value == DBNull.Value)
            return DBNull.Value;

        return value switch
        {
            bool b => b ? 1L : 0L,
            sbyte sb => (long)sb,
            byte bt => (long)bt,
            short s => (long)s,
            ushort us => (long)us,
            int i => (long)i,
            uint ui => (long)ui,
            long l => l,
            ulong ul => ul.ToString(CultureInfo.InvariantCulture),
            float f => (double)f,
            double d => d,
            decimal dec => dec.ToString(CultureInfo.InvariantCulture),
            char c => c.ToString(),
            string str => str,
            Guid g => g.ToString("D"),
            DateTime dt => (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
                .ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            DateOnly dOnly => dOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly tOnly => tOnly.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
            TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture),
            byte[] bytes => bytes,
            Enum e => Convert.ToInt64(e, CultureInfo.InvariantCulture),
            _ when !value.GetType().IsValueType => JsonSerializer.Serialize(value, DefaultJsonOptions),
            _ => value
        };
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

    public static object? ConvertDbValue(object? dbVal, Type targetType)
    {
        return NpOnTypeConverter.ConvertDbValue(dbVal, targetType);
    }
}
