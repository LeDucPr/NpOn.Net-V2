using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using MongoDB.Bson;

namespace Common.Infrastructures.NpOn.MongoDbExtCm.Results;

/// <summary>
/// Schema info of Field/Column in MongoDB.
/// </summary>
public class MongoColumnInfo
{
    public string ColumnName { get; }
    public Type DotNetType { get; }
    public string BsonTypeName { get; }
    public BsonType BsonType { get; }

    public MongoColumnInfo(string columnName, Type dotNetType, string bsonTypeName, BsonType bsonType)
    {
        ColumnName = columnName;
        DotNetType = dotNetType;
        BsonTypeName = bsonTypeName;
        BsonType = bsonType;
    }
}

/// <summary>
/// Wrapper (Row/BsonDocument) of MongoDB
/// </summary>
public class MongoRowWrapper : NpOnWrapperResult<BsonDocument, IReadOnlyDictionary<string, INpOnCell>>, INpOnRowWrapper
{
    private readonly IReadOnlyDictionary<string, MongoColumnInfo> _schemaMap;

    public MongoRowWrapper(BsonDocument parent, IReadOnlyDictionary<string, MongoColumnInfo> schemaMap) : base(parent)
    {
        _schemaMap = schemaMap;
    }

    protected override IReadOnlyDictionary<string, INpOnCell> CreateResult()
    {
        var dictionary = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase);

        foreach (var schemaInfo in _schemaMap.Values)
        {
            Parent.TryGetValue(schemaInfo.ColumnName, out var bsonValue);

            if (bsonValue == null || bsonValue.IsBsonNull || bsonValue.IsBsonUndefined)
            {
                var nullableDotNetType = schemaInfo.DotNetType.IsValueType
                    ? typeof(Nullable<>).MakeGenericType(schemaInfo.DotNetType)
                    : schemaInfo.DotNetType;
                var nullCellType = typeof(NpOnCell<>).MakeGenericType(nullableDotNetType);
                var nullCell = (INpOnCell)Activator.CreateInstance(nullCellType,
                    new object?[] { null, schemaInfo.DotNetType.ToDbType(), schemaInfo.BsonTypeName, false })!;
                dictionary.Add(schemaInfo.ColumnName, nullCell);
                continue;
            }

            var cellValue = MongoDbUtils.ConvertBsonValue(bsonValue);
            var actualDotNetType = cellValue == null
                ? (schemaInfo.DotNetType.IsValueType
                    ? typeof(Nullable<>).MakeGenericType(schemaInfo.DotNetType)
                    : schemaInfo.DotNetType)
                : (schemaInfo.DotNetType.IsAssignableFrom(cellValue.GetType())
                    ? schemaInfo.DotNetType
                    : cellValue.GetType());

            var genericCellType = typeof(NpOnCell<>).MakeGenericType(actualDotNetType);
            var cell = (INpOnCell)Activator.CreateInstance(genericCellType,
                new object?[] { cellValue, actualDotNetType.ToDbType(), MongoDbUtils.GetBsonTypeName(bsonValue.BsonType), false })!;
            dictionary.Add(schemaInfo.ColumnName, cell);
        }

        return dictionary;
    }

    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => Result;
}

/// <summary>
/// Wrapper (Column/Field) of MongoDB.
/// </summary>
public class MongoColumnWrapper : NpOnWrapperResult<IReadOnlyList<BsonDocument>, IReadOnlyDictionary<int, INpOnCell>>,
    INpOnColumnWrapper
{
    private readonly string _columnName;
    private readonly IReadOnlyDictionary<string, MongoColumnInfo> _schemaMap;

    public MongoColumnWrapper(IReadOnlyList<BsonDocument> parent, string columnName,
        IReadOnlyDictionary<string, MongoColumnInfo> schemaMap) : base(parent)
    {
        _columnName = columnName;
        _schemaMap = schemaMap;
    }

    protected override IReadOnlyDictionary<int, INpOnCell> CreateResult()
    {
        var dictionary = new Dictionary<int, INpOnCell>();

        for (int i = 0; i < Parent.Count; i++)
        {
            var rowDocument = Parent[i];
            var rowWrapper = new MongoRowWrapper(rowDocument, _schemaMap);
            var cell = rowWrapper.Result[_columnName];
            dictionary.Add(i, cell);
        }

        return dictionary;
    }

    public IReadOnlyDictionary<int, INpOnCell> GetColumnWrapper() => Result;
}

/// <summary>
/// Custom MongoDB.
/// </summary>
public class MongoColumnCollection : IReadOnlyDictionary<string, MongoColumnWrapper>,
    IReadOnlyDictionary<int, MongoColumnWrapper>, INpOnCollectionWrapper
{
    private readonly List<MongoColumnWrapper> _columnWrappers;
    private readonly IReadOnlyDictionary<string, int> _nameToIndexMap;

    public MongoColumnCollection(IReadOnlyList<BsonDocument> allRows,
        IReadOnlyDictionary<string, MongoColumnInfo> schemaMap)
    {
        var nameToIndexMap = new Dictionary<string, int>();
        _columnWrappers = new List<MongoColumnWrapper>(schemaMap.Count);

        int i = 0;
        foreach (var schemaInfo in schemaMap.Values)
        {
            nameToIndexMap.Add(schemaInfo.ColumnName, i++);
            _columnWrappers.Add(new MongoColumnWrapper(allRows, schemaInfo.ColumnName, schemaMap));
        }

        _nameToIndexMap = nameToIndexMap;
    }

    // --- Implementation ---

    public MongoColumnWrapper this[string columnName] => _columnWrappers[_nameToIndexMap[columnName]];
    public MongoColumnWrapper this[int columnIndex] => _columnWrappers[columnIndex];

    public IEnumerable<string> Keys => _nameToIndexMap.Keys;
    public IEnumerable<MongoColumnWrapper> Values => _columnWrappers;
    public int Count => _columnWrappers.Count;
    public bool ContainsKey(string key) => _nameToIndexMap.ContainsKey(key);

    public bool TryGetValue(string key, out MongoColumnWrapper value)
    {
        if (_nameToIndexMap.TryGetValue(key, out int index))
        {
            value = _columnWrappers[index];
            return true;
        }

        value = null!;
        return false;
    }

    public IEnumerator<KeyValuePair<string, MongoColumnWrapper>> GetEnumerator()
    {
        foreach (var pair in _nameToIndexMap)
        {
            yield return new KeyValuePair<string, MongoColumnWrapper>(pair.Key, _columnWrappers[pair.Value]);
        }
    }

    IEnumerable<int> IReadOnlyDictionary<int, MongoColumnWrapper>.Keys => Enumerable.Range(0, Count);

    bool IReadOnlyDictionary<int, MongoColumnWrapper>.ContainsKey(int key) => key >= 0 && key < Count;

    bool IReadOnlyDictionary<int, MongoColumnWrapper>.TryGetValue(int key, out MongoColumnWrapper value)
    {
        if (key >= 0 && key < Count)
        {
            value = _columnWrappers[key];
            return true;
        }

        value = null!;
        return false;
    }

    IEnumerator<KeyValuePair<int, MongoColumnWrapper>> IEnumerable<KeyValuePair<int, MongoColumnWrapper>>.
        GetEnumerator()
    {
        for (int i = 0; i < Count; i++)
        {
            yield return new KeyValuePair<int, MongoColumnWrapper>(i, _columnWrappers[i]);
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public IReadOnlyDictionary<int, INpOnColumnWrapper?> GetColumnWrapperByIndexes(int[] indexes)
    {
        indexes = indexes.OrderByDescending(x => x).Where(x => x >= 0 && x < Count).Distinct().ToArray();
        Dictionary<int, INpOnColumnWrapper?> result = new();
        foreach (var index in indexes)
            result.Add(index, _columnWrappers[index]);
        return result;
    }

    public IReadOnlyDictionary<string, INpOnColumnWrapper?> GetColumnWrapperByColumnNames(string[]? columnNames = null)
    {
        columnNames ??= Keys.ToArray(); // get all
        Dictionary<string, INpOnColumnWrapper?> result = new();
        foreach (var colName in columnNames)
            if (TryGetValue(colName, out var value))
                result.Add(colName, value);
        return result;
    }
}

/// <summary>
/// BsonDocument
/// </summary>
public class MongoResultSetWrapper : NpOnWrapperResult, INpOnTableWrapper
{
    private readonly IReadOnlyList<BsonDocument> _allRows;
    private readonly IReadOnlyDictionary<string, MongoColumnInfo> _schemaMap;

    public IReadOnlyDictionary<int, MongoRowWrapper> Rows { get; }
    public MongoColumnCollection Columns { get; }

    public MongoResultSetWrapper(List<BsonDocument>? documents = null)
    {
        if (documents == null)
        {
            SetFail(EDbError.MongoDbBsonDocumentNull);
            _allRows = new List<BsonDocument>();
            _schemaMap = new Dictionary<string, MongoColumnInfo>();
            Rows = new Dictionary<int, MongoRowWrapper>();
            Columns = new MongoColumnCollection(_allRows, _schemaMap);
            return;
        }

        _allRows = documents;

        var schemaMap = new Dictionary<string, MongoColumnInfo>();
        var allKeys = _allRows.SelectMany(doc => doc.Names).Distinct();

        foreach (var key in allKeys)
        {
            BsonValue? sampleValue = null;
            foreach (var doc in _allRows)
            {
                if (doc.TryGetValue(key, out var val) && val != null && !val.IsBsonNull && !val.IsBsonUndefined)
                {
                    sampleValue = val;
                    break;
                }
            }

            var bsonType = sampleValue?.BsonType ?? BsonType.Null;

            var schemaInfo = new MongoColumnInfo(
                key,
                MongoDbUtils.GetDotNetType(bsonType),
                MongoDbUtils.GetBsonTypeName(bsonType),
                bsonType
            );
            schemaMap.Add(key, schemaInfo);
        }

        _schemaMap = schemaMap;

        Rows = _allRows
            .Select((doc, index) => new { doc, index })
            .ToDictionary(
                item => item.index,
                item => new MongoRowWrapper(item.doc, _schemaMap)
            );

        Columns = new MongoColumnCollection(_allRows, _schemaMap);
        SetSuccess();
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers
    {
        get
        {
            Dictionary<int, INpOnRowWrapper?> result = new();
            foreach (var row in Rows)
                result.Add(row.Key, row.Value);
            return result;
        }
    }

    public INpOnCollectionWrapper CollectionWrappers => Columns;
}