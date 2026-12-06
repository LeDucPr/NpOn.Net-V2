using System.Data;
using System.Runtime.CompilerServices;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transfers;

namespace Common.Extensions.NpOn.BaseDbFactory.Transfers;

/// <summary>
/// Universal tabular <see cref="IDataSourceReader"/> backed by any <see cref="IDbFactoryWrapper"/>.
/// Reads pages with keyset or offset pagination and detects stuck cursors to guarantee termination.
/// </summary>
public sealed class FactoryDataSourceReader : IDataSourceReader
{
    private const int EmptyCount = 0;
    private const int FirstIndex = 0;
    private const int MinimumPageSize = 1;
    private const long ZeroRows = 0L;

    private readonly IDbFactoryWrapper _factoryWrapper;

    public FactoryDataSourceReader(IDbFactoryWrapper factoryWrapper)
    {
        _factoryWrapper = factoryWrapper ?? throw new ArgumentNullException(nameof(factoryWrapper));
    }

    public EDb DbType => _factoryWrapper.GetDbType();

    public ETransferCapability Capabilities => DbType.GetTransferCapability();

    public async IAsyncEnumerable<DataTransferBatch> ReadBatchesAsync(
        DataTransferOptions options,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Capabilities.HasFlag(ETransferCapability.ReadTabular))
            throw new NotSupportedException($"Database '{DbType}' does not support tabular read transfer.");

        string safeTable = SqlIdentifierValidator.EnsureValidIdentifier(options.SourceTable, nameof(options.SourceTable));
        string? safeSortColumn = string.IsNullOrWhiteSpace(options.SortColumn)
            ? null
            : SqlIdentifierValidator.EnsureValidIdentifier(options.SortColumn, nameof(options.SortColumn));

        int configuredPageSize = options.PageSize > EmptyCount
            ? options.PageSize
            : DataTransferOptions.DefaultPageSize;

        if (options.MaxRows.HasValue && options.MaxRows.Value <= ZeroRows)
            yield break;

        object? lastCursor = null;
        int pageOffset = EmptyCount;
        int batchIndex = EmptyCount;
        long totalRead = ZeroRows;
        IReadOnlyList<DataTransferColumnSchema>? cachedSchema = null;

        while (!ct.IsCancellationRequested)
        {
            int effectivePageSize = configuredPageSize;
            if (options.MaxRows.HasValue)
            {
                long remaining = options.MaxRows.Value - totalRead;
                if (remaining <= ZeroRows)
                    yield break;
                effectivePageSize = (int)Math.Min(configuredPageSize, remaining);
            }

            effectivePageSize = Math.Max(MinimumPageSize, effectivePageSize);

            var (commandText, parameters) = UniversalDataTransferDialect.BuildReadPageCommand(
                DbType,
                safeTable,
                safeSortColumn,
                lastCursor,
                effectivePageSize,
                pageOffset);

            var dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
            INpOnWrapperResult? result = await _factoryWrapper.ExecuteAsync(dbCommand).ConfigureAwait(false);

            if (result == null || !result.Status)
            {
                result?.Dispose();
                throw new InvalidOperationException(
                    $"Failed to read batch {batchIndex} from {DbType} table '{safeTable}'.");
            }

            IReadOnlyList<INpOnRowWrapper> extractedRows = ExtractRows(result);
            int rawBatchCount = extractedRows.Count;
            if (rawBatchCount == EmptyCount)
            {
                result.Dispose();
                yield break;
            }

            IReadOnlyList<INpOnRowWrapper> batchRows = extractedRows;
            if (options.MaxRows.HasValue && totalRead + rawBatchCount > options.MaxRows.Value)
            {
                int allowed = (int)(options.MaxRows.Value - totalRead);
                batchRows = extractedRows.Take(allowed).ToList();
            }

            cachedSchema ??= ExtractColumnSchema(batchRows, options);

            object? nextCursor;
            bool hasMore;

            if (safeSortColumn != null)
            {
                INpOnRowWrapper lastRow = batchRows[^1];
                nextCursor = ReadCellValueCaseInsensitive(lastRow.GetRowWrapper(), safeSortColumn);

                bool cursorAdvanced = nextCursor != null && !AreCursorsEqual(lastCursor, nextCursor);
                bool reachedMax = options.MaxRows.HasValue && totalRead + batchRows.Count >= options.MaxRows.Value;
                hasMore = cursorAdvanced && !reachedMax && rawBatchCount >= effectivePageSize;
            }
            else
            {
                pageOffset += batchRows.Count;
                nextCursor = pageOffset;
                bool supportsOffsetPagination = DbType is not (EDb.Cassandra or EDb.ScyllaDb);
                bool reachedMax = options.MaxRows.HasValue && totalRead + batchRows.Count >= options.MaxRows.Value;
                hasMore = supportsOffsetPagination && !reachedMax && rawBatchCount >= effectivePageSize;
            }

            totalRead += batchRows.Count;

            yield return new DataTransferBatch
            {
                Result = result,
                Rows = batchRows,
                Columns = cachedSchema,
                NextCursor = nextCursor,
                HasMore = hasMore,
                BatchIndex = batchIndex++
            };

            if (!hasMore)
                yield break;

            lastCursor = nextCursor;
        }
    }

    internal static IReadOnlyList<INpOnRowWrapper> ExtractRows(INpOnWrapperResult result)
    {
        if (result is not INpOnTableWrapper tableWrapper)
            return [];

        // Prefer FlatData / RawData when available: preserves exact null values without non-nullable Cell<T> coercion
        // (e.g., DuckDbCell<int> coercing null -> 0) and avoids unnecessary RowWrapper/Dictionary allocations.
        if (tableWrapper.FlatData is { Length: > EmptyCount } flatData
            && tableWrapper.NameToIndexMap is { Count: > EmptyCount } flatMap
            && tableWrapper.RowCount > EmptyCount
            && tableWrapper.ColCount > EmptyCount)
        {
            var orderedCols = flatMap.OrderBy(kv => kv.Value).ToArray();
            int rowCount = tableWrapper.RowCount;
            int colCount = tableWrapper.ColCount;
            var rows = new List<INpOnRowWrapper>(rowCount);

            for (int r = FirstIndex; r < rowCount; r++)
            {
                var rowValues = new object[colCount];
                int baseOffset = r * colCount;
                for (int c = FirstIndex; c < colCount && baseOffset + c < flatData.Length; c++)
                    rowValues[c] = flatData[baseOffset + c]!;
                rows.Add(new SyntheticArrayRowWrapper(rowValues, orderedCols));
            }
            return rows;
        }

        if (tableWrapper.RawData is { Count: > EmptyCount } rawData
            && tableWrapper.NameToIndexMap is { Count: > EmptyCount } rawMap)
        {
            var orderedCols = rawMap.OrderBy(kv => kv.Value).ToArray();
            var rows = new List<INpOnRowWrapper>(rawData.Count);
            foreach (object[] rawRow in rawData)
                rows.Add(new SyntheticArrayRowWrapper(rawRow, orderedCols));
            return rows;
        }

        if (tableWrapper.RowWrappers is { Count: > EmptyCount } rowWrappers)
        {
            var rows = new List<INpOnRowWrapper>(rowWrappers.Count);
            bool sequentialComplete = true;

            for (int i = FirstIndex; i < rowWrappers.Count; i++)
            {
                if (rowWrappers.TryGetValue(i, out INpOnRowWrapper? row))
                {
                    if (row != null)
                        rows.Add(row);
                }
                else
                {
                    sequentialComplete = false;
                    break;
                }
            }

            if (sequentialComplete)
                return rows;

            rows.Clear();
            foreach (var kvp in rowWrappers.OrderBy(kv => kv.Key))
            {
                if (kvp.Value != null)
                    rows.Add(kvp.Value);
            }
            return rows;
        }

        return [];
    }

    internal static IReadOnlyList<DataTransferColumnSchema> ExtractColumnSchema(
        IReadOnlyList<INpOnRowWrapper> rows,
        DataTransferOptions options)
    {
        if (rows.Count == EmptyCount)
            return [];

        var pkSet = new HashSet<string>(options.PrimaryKeyColumns ?? [], StringComparer.OrdinalIgnoreCase);
        var columnOrder = new List<string>();
        var seenColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            foreach (string colName in row.GetRowWrapper().Keys)
            {
                if (seenColumns.Add(colName))
                    columnOrder.Add(colName);
            }
        }

        var schemas = new List<DataTransferColumnSchema>(columnOrder.Count);
        foreach (string colName in columnOrder)
        {
            Type? inferredType = null;

            foreach (var row in rows)
            {
                var cells = row.GetRowWrapper();
                if (!TryGetCellCaseInsensitive(cells, colName, out INpOnCell? cell) || cell == null)
                    continue;

                if (cell.ValueAsObject != null
                    && cell.ValueAsObject != DBNull.Value
                    && (inferredType == null || inferredType == typeof(object)))
                {
                    inferredType = cell.ValueAsObject.GetType();
                }

                Type declaredType = cell.ValueType;
                if (declaredType != typeof(object) && declaredType != typeof(DBNull))
                {
                    Type? underlying = Nullable.GetUnderlyingType(declaredType);
                    inferredType ??= underlying ?? declaredType;
                }
            }

            bool isPrimaryKey = pkSet.Contains(colName);
            Type finalClrType = Nullable.GetUnderlyingType(inferredType ?? typeof(string))
                                ?? inferredType
                                ?? typeof(string);
            // Sampling batch 1 cannot guarantee later batches contain no NULLs for non-PK columns.
            schemas.Add(new DataTransferColumnSchema(
                Name: colName,
                ClrType: finalClrType,
                IsNullable: !isPrimaryKey,
                IsPrimaryKey: isPrimaryKey));
        }

        return schemas;
    }

    private static bool TryGetCellCaseInsensitive(
        IReadOnlyDictionary<string, INpOnCell> cells,
        string columnName,
        out INpOnCell? cell)
    {
        if (cells.TryGetValue(columnName, out cell))
            return true;

        foreach (var kvp in cells)
        {
            if (string.Equals(kvp.Key, columnName, StringComparison.OrdinalIgnoreCase))
            {
                cell = kvp.Value;
                return true;
            }
        }

        cell = null;
        return false;
    }

    private static object? ReadCellValueCaseInsensitive(
        IReadOnlyDictionary<string, INpOnCell> cells,
        string columnName)
    {
        return TryGetCellCaseInsensitive(cells, columnName, out INpOnCell? cell)
            ? cell?.ValueAsObject
            : null;
    }

    private static bool AreCursorsEqual(object? previous, object? current)
    {
        if (ReferenceEquals(previous, current))
            return true;
        if (previous == null || current == null)
            return false;
        return Equals(previous, current)
               || string.Equals(previous.ToString(), current.ToString(), StringComparison.Ordinal);
    }

    private sealed class SyntheticArrayRowWrapper(
        object[] values,
        KeyValuePair<string, int>[] orderedCols) : INpOnRowWrapper
    {
        private IReadOnlyDictionary<string, INpOnCell>? _cells;

        public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper()
        {
            if (_cells != null)
                return _cells;

            var dict = new Dictionary<string, INpOnCell>(orderedCols.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var (colName, colIndex) in orderedCols)
            {
                object? val = colIndex >= FirstIndex && colIndex < values.Length ? values[colIndex] : null;
                if (val == DBNull.Value)
                    val = null;
                Type valType = val?.GetType() ?? typeof(object);
                dict[colName] = new SyntheticTransferCell(val, valType);
            }

            _cells = dict;
            return _cells;
        }
    }

    private sealed class SyntheticTransferCell(object? value, Type valueType) : INpOnCell
    {
        public object? ValueAsObject { get; } = value;
        public Type ValueType { get; } = valueType;
        public DbType DbType => DbType.Object;
        public string SourceTypeName => ValueType.Name;
        public bool IsPrimaryKey => false;
    }
}
