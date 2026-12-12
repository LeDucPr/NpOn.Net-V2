using System.Data;
using MongoDB.Bson;

namespace Common.Infrastructures.NpOn.MongoDbExtCm.Results;

public static class MongoDbUtils
{
    public static string GetBsonTypeName(BsonType bsonType) => bsonType.ToString();

    public static Type GetDotNetType(BsonType bsonType) => bsonType switch
    {
        BsonType.Double => typeof(double),
        BsonType.String => typeof(string),
        BsonType.ObjectId => typeof(ObjectId),
        BsonType.Boolean => typeof(bool),
        BsonType.DateTime => typeof(DateTime),
        BsonType.Timestamp => typeof(DateTimeOffset),
        BsonType.Int32 => typeof(int),
        BsonType.Int64 => typeof(long),
        BsonType.Decimal128 => typeof(decimal),
        BsonType.Binary => typeof(byte[]),
        BsonType.RegularExpression => typeof(string),
        BsonType.JavaScript => typeof(string),
        BsonType.JavaScriptWithScope => typeof(string),
        BsonType.Symbol => typeof(string),
        BsonType.Document => typeof(MongoResultSetWrapper),
        BsonType.Array => typeof(object),
        _ => typeof(object)
    };

    /// <summary>
    /// Converts any BsonValue to its corresponding .NET representation with full null-safety,
    /// Decimal128 -> decimal, Binary UUID -> Guid, primitive BsonArray -> object?[], and nested BsonDocument -> MongoResultSetWrapper.
    /// </summary>
    public static object? ConvertBsonValue(BsonValue? bsonValue)
    {
        if (bsonValue == null || bsonValue.IsBsonNull || bsonValue.IsBsonUndefined)
            return null;

        switch (bsonValue.BsonType)
        {
            case BsonType.Int32:
                return bsonValue.AsInt32;
            case BsonType.Int64:
                return bsonValue.AsInt64;
            case BsonType.Double:
                return bsonValue.AsDouble;
            case BsonType.Boolean:
                return bsonValue.AsBoolean;
            case BsonType.String:
                return bsonValue.AsString;
            case BsonType.Decimal128:
                return Decimal128.ToDecimal(bsonValue.AsDecimal128);
            case BsonType.ObjectId:
                return bsonValue.AsObjectId;
            case BsonType.DateTime:
                return bsonValue.ToUniversalTime();
            case BsonType.Timestamp:
                return DateTimeOffset.FromUnixTimeSeconds(bsonValue.AsBsonTimestamp.Timestamp);
            case BsonType.Binary:
            {
                var bin = bsonValue.AsBsonBinaryData;
                if ((bin.SubType == BsonBinarySubType.UuidStandard || bin.SubType == BsonBinarySubType.UuidLegacy)
                    && bin.Bytes.Length == 16)
                {
                    try
                    {
                        return bin.ToGuid();
                    }
                    catch
                    {
                        return new Guid(bin.Bytes);
                    }
                }
                return bin.Bytes;
            }
            case BsonType.RegularExpression:
                return bsonValue.AsBsonRegularExpression.ToString();
            case BsonType.JavaScript:
            case BsonType.JavaScriptWithScope:
                return bsonValue.AsBsonJavaScript.Code;
            case BsonType.Symbol:
                return bsonValue.AsBsonSymbol.Name;
            case BsonType.Document:
                return new MongoResultSetWrapper([bsonValue.AsBsonDocument]);
            case BsonType.Array:
            {
                var arr = bsonValue.AsBsonArray;
                if (arr.Count > 0 && arr.All(v => v.IsBsonDocument))
                {
                    var documentsInArray = arr.Select(v => v.AsBsonDocument).ToList();
                    return new MongoResultSetWrapper(documentsInArray);
                }

                var resultArray = new object?[arr.Count];
                for (int i = 0; i < arr.Count; i++)
                {
                    resultArray[i] = ConvertBsonValue(arr[i]);
                }
                return resultArray;
            }
            default:
                return BsonTypeMapper.MapToDotNetValue(bsonValue);
        }
    }

    private static readonly Dictionary<Type, DbType> TypeMap = new()
    {
        // (String Types)
        [typeof(string)] = DbType.String,
        [typeof(char[])] = DbType.StringFixedLength,
        [typeof(char)] = DbType.StringFixedLength,
        // (Integer Types) 
        [typeof(byte)] = DbType.Byte,
        [typeof(sbyte)] = DbType.SByte,
        [typeof(short)] = DbType.Int16,
        [typeof(ushort)] = DbType.UInt16,
        [typeof(int)] = DbType.Int32,
        [typeof(uint)] = DbType.UInt32,
        [typeof(long)] = DbType.Int64,
        [typeof(ulong)] = DbType.UInt64,
        // (Floating-Point & Currency Types) 
        [typeof(float)] = DbType.Single,
        [typeof(double)] = DbType.Double,
        [typeof(decimal)] = DbType.Decimal,
        // Date & Time
        [typeof(DateTime)] = DbType.DateTime,
        [typeof(DateTimeOffset)] = DbType.DateTimeOffset,
        [typeof(TimeSpan)] = DbType.Time,
        [typeof(DateOnly)] = DbType.Date,
        [typeof(TimeOnly)] = DbType.Time,
        // (Logical & Identifier Types) 
        [typeof(bool)] = DbType.Boolean,
        [typeof(Guid)] = DbType.Guid,
        // (Binary & Special Types) 
        [typeof(byte[])] = DbType.Binary,
        [typeof(object)] = DbType.Object,
        // XML 
        [typeof(System.Xml.Linq.XDocument)] = DbType.Xml,
        [typeof(System.Xml.XmlDocument)] = DbType.Xml,
    };

    public static DbType ToDbType(this Type type)
    {
        var nonNullableType = Nullable.GetUnderlyingType(type) ?? type;
        return nonNullableType.IsEnum ? DbType.Int32 : TypeMap.GetValueOrDefault(nonNullableType, DbType.Object);
    }
}