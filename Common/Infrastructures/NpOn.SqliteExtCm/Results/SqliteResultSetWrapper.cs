using System.Collections;
using System.Data.Common;
using Common.Extensions.NpOn.CommonDb.Results;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.NpOn.SqliteExtCm.Results;

public class SqliteRowWrapper : INpOnRowWrapper, INpOnWrapperResult<object[], IReadOnlyDictionary<string, INpOnCell>>
{
    private object[] _parent;
    private Func<object[], IReadOnlyDictionary<string, INpOnCell>> _mapper;
    private IReadOnlyDictionary<string, INpOnCell>? _result;

    public SqliteRowWrapper(object[] parent, Func<object[], IReadOnlyDictionary<string, INpOnCell>> mapper)
    {
        _parent = parent;
        _mapper = mapper;
        _result = null;
    }

    public void ReInit(object[] parent, Func<object[], IReadOnlyDictionary<string, INpOnCell>> mapper)
    {
        _parent = parent;
        _mapper = mapper;
        _result = null;
    }

    public object[] Parent => _parent;
    public IReadOnlyDictionary<string, INpOnCell> Result => GetRowWrapper();
    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => _result ??= _mapper(_parent);

    public void SetSuccess() { }
    public INpOnWrapperResult SetFail(EDbError error) => this;
    public INpOnWrapperResult SetFail(string errorString) => this;
    public INpOnWrapperResult SetFail(Exception ex) => this;
    public long QueryTimeMilliseconds => 0;
    public bool Status => true;
    public void Dispose() => _result = null;
}

public class SqliteColumnWrapper : NpOnWrapperResult<List<object[]>, IReadOnlyDictionary<int, INpOnCell>>,
    INpOnColumnWrapper
{
    private readonly Func<List<object[]>, IReadOnlyDictionary<int, INpOnCell>> _mapper;

    public SqliteColumnWrapper(List<object[]> parent,
        Func<List<object[]>, IReadOnlyDictionary<int, INpOnCell>> mapper) : base(parent)
    {
        _mapper = mapper;
    }

    protected override IReadOnlyDictionary<int, INpOnCell> CreateResult() => _mapper(Parent);
    public IReadOnlyDictionary<int, INpOnCell> GetColumnWrapper() => Result;
}

public class SqliteColumnCollection : IReadOnlyDictionary<string, SqliteColumnWrapper>,
    IReadOnlyDictionary<int, SqliteColumnWrapper>, INpOnCollectionWrapper
{
    private readonly List<SqliteColumnWrapper> _columnWrappers;
    private readonly IReadOnlyDictionary<string, int> _nameToIndexMap;

    public SqliteColumnCollection(List<object[]> data, IReadOnlyDictionary<string, NpOnColumnSchemaInfo> schemaMap,
        IReadOnlyDictionary<string, int> nameToIndexMap)
    {
        _nameToIndexMap = nameToIndexMap;
        _columnWrappers = new List<SqliteColumnWrapper>(schemaMap.Count);

        foreach (var schemaInfo in schemaMap.Values)
        {
            var mapper = SqliteMappingExtensions.CreateColumnMapper(schemaInfo.ColumnName, schemaMap, nameToIndexMap);
            _columnWrappers.Add(new SqliteColumnWrapper(data, mapper));
        }
    }

    public SqliteColumnWrapper this[string columnName] => _columnWrappers[_nameToIndexMap[columnName]];
    public SqliteColumnWrapper this[int columnIndex] => _columnWrappers[columnIndex];
    public IEnumerable<string> Keys => _nameToIndexMap.Keys;
    public IEnumerable<SqliteColumnWrapper> Values => _columnWrappers;
    public int Count => _columnWrappers.Count;
    public bool ContainsKey(string key) => _nameToIndexMap.ContainsKey(key);

    public bool TryGetValue(string key, out SqliteColumnWrapper value)
    {
        if (_nameToIndexMap.TryGetValue(key, out int index))
        {
            value = _columnWrappers[index];
            return true;
        }
        value = null!;
        return false;
    }

    public IEnumerator<KeyValuePair<string, SqliteColumnWrapper>> GetEnumerator()
    {
        foreach (var pair in _nameToIndexMap)
            yield return new KeyValuePair<string, SqliteColumnWrapper>(pair.Key, _columnWrappers[pair.Value]);
    }

    IEnumerable<int> IReadOnlyDictionary<int, SqliteColumnWrapper>.Keys => Enumerable.Range(0, Count);
    bool IReadOnlyDictionary<int, SqliteColumnWrapper>.ContainsKey(int key) => key >= 0 && key < Count;

    bool IReadOnlyDictionary<int, SqliteColumnWrapper>.TryGetValue(int key, out SqliteColumnWrapper value)
    {
        if (key >= 0 && key < Count)
        {
            value = _columnWrappers[key];
            return true;
        }
        value = null!;
        return false;
    }

    IEnumerator<KeyValuePair<int, SqliteColumnWrapper>> IEnumerable<KeyValuePair<int, SqliteColumnWrapper>>.GetEnumerator()
    {
        for (int i = 0; i < Count; i++)
            yield return new KeyValuePair<int, SqliteColumnWrapper>(i, _columnWrappers[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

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
        columnNames ??= Keys.ToArray();
        Dictionary<string, INpOnColumnWrapper?> result = new();
        foreach (var colName in columnNames)
            if (TryGetValue(colName, out var value))
                result.Add(colName, value);
        return result;
    }
}

public class SqliteRowWrapperDictionaryView : IReadOnlyDictionary<int, INpOnRowWrapper?>
{
    private readonly SqliteResultSetWrapper _owner;

    public SqliteRowWrapperDictionaryView(SqliteResultSetWrapper owner) => _owner = owner;

    public INpOnRowWrapper? this[int key] => _owner.GetRowWrapperAt(key);
    public IEnumerable<int> Keys => Enumerable.Range(0, _owner.ActiveRowCount);
    public IEnumerable<INpOnRowWrapper?> Values
    {
        get
        {
            for (int i = 0; i < _owner.ActiveRowCount; i++)
                yield return _owner.GetRowWrapperAt(i);
        }
    }
    public int Count => _owner.ActiveRowCount;
    public bool ContainsKey(int key) => key >= 0 && key < _owner.ActiveRowCount;

    public bool TryGetValue(int key, out INpOnRowWrapper? value)
    {
        if (ContainsKey(key))
        {
            value = _owner.GetRowWrapperAt(key);
            return true;
        }
        value = null;
        return false;
    }

    public IEnumerator<KeyValuePair<int, INpOnRowWrapper?>> GetEnumerator()
    {
        for (int i = 0; i < _owner.ActiveRowCount; i++)
            yield return new KeyValuePair<int, INpOnRowWrapper?>(i, _owner.GetRowWrapperAt(i));
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class SqliteResultSetWrapper : NpOnWrapperResult, INpOnTableWrapper
{
    private readonly List<object[]> _data = new();
    private readonly List<SqliteRowWrapper> _pooledRows = new();
    private int _activeRowCount;
    private IReadOnlyDictionary<string, int> _nameToIndexMap = null!;
    private IReadOnlyList<string>? _primaryKeyColumns;
    private Func<object[], IReadOnlyDictionary<string, INpOnCell>>? _rowMapper;
    private readonly SqliteRowWrapperDictionaryView _rowWrappersView;
    private Func<SqliteColumnCollection>? _columnsFactory;
    private SqliteColumnCollection? _columns;

    public IReadOnlyDictionary<string, int> NameToIndexMap => _nameToIndexMap;
    public IReadOnlyList<object[]> Rows => _data;
    IReadOnlyList<object[]>? INpOnTableWrapper.RawData => null; // Route through Dynamic IL Emit RowWrapper + NpOnTypeConverter for SQLite affinity widening (Int64/Double/Text)
    public IReadOnlyList<string>? PrimaryKeyColumns => _primaryKeyColumns;
    public Action<SqliteResultSetWrapper>? ReturnToPool { get; set; }
    public int ActiveRowCount => _activeRowCount;
    public int RecordsAffected { get; private set; }

    public SqliteRowWrapper? GetRowWrapperAt(int index)
    {
        if (index >= 0 && index < _activeRowCount && _rowMapper != null)
        {
            while (_pooledRows.Count <= index)
                _pooledRows.Add(new SqliteRowWrapper(_data[_pooledRows.Count], _rowMapper));

            _pooledRows[index].ReInit(_data[index], _rowMapper);
            return _pooledRows[index];
        }
        return null;
    }

    public SqliteResultSetWrapper()
    {
        _rowWrappersView = new SqliteRowWrapperDictionaryView(this);
    }

    public SqliteResultSetWrapper(DbDataReader? reader = null) : this()
    {
        Init(reader);
    }

    public void Init(DbDataReader? reader)
    {
        Reset();

        if (reader == null)
        {
            SetFail(EDbError.SqliteDataTableNull);
            return;
        }

        RecordsAffected = reader.RecordsAffected;

        if (reader.FieldCount == 0 || !reader.HasRows)
        {
            SetSuccess();
            return;
        }

        var schemaMap = new Dictionary<string, NpOnColumnSchemaInfo>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
        var nameToIndexMap = new Dictionary<string, int>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
        var pkCols = new List<string>();

        for (int i = 0; i < reader.FieldCount; i++)
        {
            var columnName = reader.GetName(i);
            var sqliteType = reader.GetDataTypeName(i) ?? "TEXT";
            var fieldType = reader.GetFieldType(i) ?? typeof(object);
            if (fieldType.IsValueType && Nullable.GetUnderlyingType(fieldType) == null)
                fieldType = typeof(Nullable<>).MakeGenericType(fieldType);

            var schemaInfo = new NpOnColumnSchemaInfo(
                columnName,
                fieldType,
                sqliteType,
                i == 0);
            schemaMap[columnName] = schemaInfo;
            nameToIndexMap[columnName] = i;
        }

        if (reader.FieldCount > 0)
            pkCols.Add(reader.GetName(0));

        _nameToIndexMap = nameToIndexMap;
        _primaryKeyColumns = pkCols;

        var normalizeMethod = typeof(SqliteUtils).GetMethod(nameof(SqliteUtils.NormalizeSqliteValue), [typeof(object)]);
        var mapper = reader.CreateArrayRowMapper(normalizeMethod);

        while (reader.Read())
            _data.Add(mapper(reader));

        _activeRowCount = _data.Count;
        _rowMapper = SqliteMappingExtensions.CreateRowMapper(schemaMap, nameToIndexMap);
        _columnsFactory = () => new SqliteColumnCollection(_data, schemaMap, nameToIndexMap);

        SetSuccess();
    }

    public void Reset()
    {
        _activeRowCount = 0;
        RecordsAffected = 0;
        _data.Clear();
        _nameToIndexMap = null!;
        _primaryKeyColumns = null;
        _rowMapper = null;
        _columnsFactory = null;
        _columns = null;
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rowWrappersView;
    public INpOnCollectionWrapper CollectionWrappers => _columns ??= (_columnsFactory?.Invoke() ?? null!);

    public override void Dispose()
    {
        ReturnToPool?.Invoke(this);
    }
}
