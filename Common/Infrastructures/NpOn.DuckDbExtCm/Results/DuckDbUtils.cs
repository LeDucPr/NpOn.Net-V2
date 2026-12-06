using System.Data;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;

namespace Common.Infrastructures.NpOn.DuckDbExtCm.Results;

public static class DuckDbUtils
{
    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static object? NormalizeDuckDbValue(object? value)
    {
        if (value == null || value == DBNull.Value)
            return null;

        // DuckDB.NET returns BLOB columns as Stream (UnmanagedMemoryStream)
        if (value is Stream stream)
        {
            using var ms = new MemoryStream();
            if (stream.CanSeek)
                stream.Position = 0;
            stream.CopyTo(ms);
            stream.Dispose();
            return ms.ToArray();
        }

        return value;
    }

    public static object ConvertToDuckDbParameterValue(object? value)
    {
        if (value == null || value == DBNull.Value)
            return DBNull.Value;

        return value switch
        {
            DateTime dt => dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime(),
            DateTimeOffset dto => dto.UtcDateTime,
            DateOnly dOnly => dOnly,
            TimeOnly tOnly => tOnly,
            TimeSpan ts => ts,
            Guid g => g,
            BigInteger bi => bi,
            byte[] bytes => bytes,
            char c => c.ToString(),
            Enum e => Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()), CultureInfo.InvariantCulture),
            _ when value is not string && !value.GetType().IsValueType => JsonSerializer.Serialize(value, DefaultJsonOptions),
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
                _ when underlyingType == typeof(BigInteger) => DbType.VarNumeric,
                _ => DbType.Object
            }
        };
    }

    public static object? ConvertDbValue(object? dbVal, Type targetType)
    {
        if (dbVal is BigInteger bi)
        {
            var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (underlying == typeof(BigInteger)) return bi;
            if (underlying == typeof(decimal)) return (decimal)bi;
            if (underlying == typeof(long)) return (long)bi;
            if (underlying == typeof(ulong)) return (ulong)bi;
            if (underlying == typeof(string)) return bi.ToString(CultureInfo.InvariantCulture);
        }

        return NpOnTypeConverter.ConvertDbValue(dbVal, targetType);
    }
}
