using System.Data;

namespace Common.Extensions.NpOn.CommonDb.Bulk;

/// <summary>
/// Lightweight, zero-copy streaming <see cref="IDataReader"/> adapter over pre-extracted column names and row arrays.
/// Feeds directly into native ADO.NET bulk loaders (<c>SqlBulkCopy</c>, <c>MySqlBulkCopy</c>, etc.)
/// without allocating intermediate <see cref="DataTable"/> objects.
/// </summary>
public sealed class ObjectArrayDataReader : IDataReader
{
    private readonly IReadOnlyList<string> _columns;
    private readonly IReadOnlyList<object?[]> _rows;
    private readonly Dictionary<string, int> _ordinals;
    private int _rowIndex = -1;
    private bool _isClosed;

    public ObjectArrayDataReader(IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows)
    {
        _columns = columns ?? throw new ArgumentNullException(nameof(columns));
        _rows = rows ?? throw new ArgumentNullException(nameof(rows));
        _ordinals = new Dictionary<string, int>(columns.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < columns.Count; i++)
        {
            _ordinals[columns[i]] = i;
        }
    }

    public int FieldCount => _columns.Count;
    public int Depth => 0;
    public bool IsClosed => _isClosed;
    public int RecordsAffected => -1;

    public object this[int i] => GetValue(i);
    public object this[string name] => GetValue(GetOrdinal(name));

    public bool Read()
    {
        if (_isClosed) return false;
        _rowIndex++;
        return _rowIndex < _rows.Count;
    }

    public bool NextResult() => false;

    public void Close() => _isClosed = true;

    public void Dispose() => _isClosed = true;

    public string GetName(int i) => _columns[i];

    public int GetOrdinal(string name)
    {
        if (_ordinals.TryGetValue(name, out int idx))
            return idx;
        throw new IndexOutOfRangeException($"Column '{name}' does not exist in ObjectArrayDataReader.");
    }

    public object GetValue(int i)
    {
        object? val = _rows[_rowIndex][i];
        return val ?? DBNull.Value;
    }

    public int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, _columns.Count);
        var row = _rows[_rowIndex];
        for (int i = 0; i < count; i++)
        {
            values[i] = row[i] ?? DBNull.Value;
        }
        return count;
    }

    public bool IsDBNull(int i)
    {
        object? val = _rows[_rowIndex][i];
        return val == null || val is DBNull;
    }

    public Type GetFieldType(int i)
    {
        if (_rowIndex >= 0 && _rowIndex < _rows.Count)
        {
            var val = _rows[_rowIndex][i];
            if (val != null && val is not DBNull)
                return val.GetType();
        }
        for (int r = 0; r < _rows.Count; r++)
        {
            var val = _rows[r][i];
            if (val != null && val is not DBNull)
                return val.GetType();
        }
        return typeof(object);
    }

    public string GetDataTypeName(int i) => GetFieldType(i).Name;
    public bool GetBoolean(int i) => Convert.ToBoolean(GetValue(i));
    public byte GetByte(int i) => Convert.ToByte(GetValue(i));
    public char GetChar(int i) => Convert.ToChar(GetValue(i));
    public DateTime GetDateTime(int i) => Convert.ToDateTime(GetValue(i));
    public decimal GetDecimal(int i) => Convert.ToDecimal(GetValue(i));
    public double GetDouble(int i) => Convert.ToDouble(GetValue(i));
    public float GetFloat(int i) => Convert.ToSingle(GetValue(i));
    public Guid GetGuid(int i) => (Guid)GetValue(i);
    public short GetInt16(int i) => Convert.ToInt16(GetValue(i));
    public int GetInt32(int i) => Convert.ToInt32(GetValue(i));
    public long GetInt64(int i) => Convert.ToInt64(GetValue(i));
    public string GetString(int i) => Convert.ToString(GetValue(i)) ?? string.Empty;

    public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length)
    {
        if (GetValue(i) is not byte[] bytes) return 0;
        if (buffer == null) return bytes.Length;
        int copyLen = (int)Math.Min(length, bytes.Length - fieldOffset);
        if (copyLen <= 0) return 0;
        Array.Copy(bytes, fieldOffset, buffer, bufferoffset, copyLen);
        return copyLen;
    }

    public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length)
    {
        string s = GetString(i);
        if (buffer == null) return s.Length;
        int copyLen = (int)Math.Min(length, s.Length - fieldoffset);
        if (copyLen <= 0) return 0;
        s.CopyTo((int)fieldoffset, buffer, bufferoffset, copyLen);
        return copyLen;
    }

    public IDataReader GetData(int i) => throw new NotSupportedException();

    public DataTable GetSchemaTable()
    {
        var schema = new DataTable("SchemaTable");
        schema.Columns.Add("ColumnName", typeof(string));
        schema.Columns.Add("ColumnOrdinal", typeof(int));
        schema.Columns.Add("DataType", typeof(Type));
        for (int i = 0; i < _columns.Count; i++)
        {
            schema.Rows.Add(_columns[i], i, GetFieldType(i));
        }
        return schema;
    }
}
