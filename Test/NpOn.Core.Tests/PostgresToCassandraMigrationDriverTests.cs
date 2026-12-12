using Common.Extensions.NpOn.BaseDbFactory.Transfers;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transfers;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using NpgsqlTypes;
using Xunit;

namespace NpOn.Core.Tests;

/// <summary>
/// Driver conversion test suite migrated from the retired <c>NpOn.MigrationService</c>.
/// Verifies PostgreSQL -&gt; Cassandra/ScyllaDB table conversion via <see cref="UniversalDataTransferOrchestrator"/>,
/// automatic primary-key / <c>ctid</c> sort-column resolution, SQL identifier injection guards,
/// empty/multi-row accumulation, and partial-failure preservation.
/// </summary>
public sealed class PostgresToCassandraMigrationDriverTests
{
    private const string PostgresDefaultSortColumn = "ctid";
    private const string IndexColumnKey = "column_name";
    private const int ZeroRows = 0;

    private static readonly string[] AccountMigrationTables =
    [
        "acc_srv_account",
        "acc_srv_account_address",
        "acc_srv_account_login"
    ];

    [Fact]
    public async Task TransferTables_PostgresToCassandra_SingleRowPerTable_TransfersAllThreeTables()
    {
        var pg = new StubPostgresSourceWrapper(rowsPerTable: 1, resolvedPkColumn: "id");
        var cass = new StubCassandraTargetWrapper();

        var result = await RunPostgresToCassandraTransferAsync(pg, cass, AccountMigrationTables);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(3, result.TotalRowsWritten);
        Assert.Equal(3, cass.TransferredRowCount);
        Assert.Equal(AccountMigrationTables, cass.TransferredTables);
        Assert.All(result.ResolvedSortColumns.Values, col => Assert.Equal("id", col));
    }

    [Fact]
    public async Task TransferTables_PostgresToCassandra_EmptySource_ReturnsZeroRowsWritten()
    {
        var pg = new StubPostgresSourceWrapper(rowsPerTable: ZeroRows, resolvedPkColumn: "id");
        var cass = new StubCassandraTargetWrapper();

        var result = await RunPostgresToCassandraTransferAsync(pg, cass, AccountMigrationTables);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(ZeroRows, result.TotalRowsWritten);
        Assert.Equal(ZeroRows, cass.TransferredRowCount);
    }

    [Fact]
    public async Task TransferTables_PostgresToCassandra_MultiRowSource_AccumulatesExactRowCount()
    {
        const int rowsPerTable = 2;
        var pg = new StubPostgresSourceWrapper(rowsPerTable: rowsPerTable, resolvedPkColumn: "id");
        var cass = new StubCassandraTargetWrapper();

        var result = await RunPostgresToCassandraTransferAsync(pg, cass, AccountMigrationTables);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(rowsPerTable * AccountMigrationTables.Length, result.TotalRowsWritten);
        Assert.Equal(rowsPerTable * AccountMigrationTables.Length, cass.TransferredRowCount);
    }

    [Fact]
    public async Task TransferTables_PostgresToCassandra_PartialFailureOnSecondTable_PreservesFirstTableCount()
    {
        const int rowsPerTable = 2;
        var pg = new StubPostgresSourceWrapper(rowsPerTable: rowsPerTable, resolvedPkColumn: "id");
        var cass = new StubCassandraTargetWrapper(failOnTable: "acc_srv_account_address");

        var result = await RunPostgresToCassandraTransferAsync(pg, cass, AccountMigrationTables);

        Assert.False(result.Succeeded);
        Assert.Equal(rowsPerTable, result.TotalRowsWritten);
        Assert.Contains("acc_srv_account_address", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResolveBestSortColumn_WhenTableHasNoPrimaryKeyOrInvalidName_FallsBackToPostgresCtid()
    {
        var pgNoPk = new StubPostgresSourceWrapper(rowsPerTable: 1, resolvedPkColumn: null);
        string fallbackEmpty = await ResolveBestSortColumnAsync(pgNoPk, "acc_srv_account");
        Assert.Equal(PostgresDefaultSortColumn, fallbackEmpty);

        var pgInvalidCol = new StubPostgresSourceWrapper(rowsPerTable: 1, resolvedPkColumn: "id; DROP TABLE users;--");
        string fallbackUnsafe = await ResolveBestSortColumnAsync(pgInvalidCol, "acc_srv_account");
        Assert.Equal(PostgresDefaultSortColumn, fallbackUnsafe);
    }

    [Theory]
    [InlineData("acc_srv_account; DROP TABLE users;--")]
    [InlineData("invalid table name")]
    [InlineData("")]
    public async Task TransferTables_WithUnsafeTableIdentifier_ThrowsArgumentException(string unsafeTableName)
    {
        var pg = new StubPostgresSourceWrapper(rowsPerTable: 1, resolvedPkColumn: "id");
        var cass = new StubCassandraTargetWrapper();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            RunPostgresToCassandraTransferAsync(pg, cass, [unsafeTableName]));
    }

    private static async Task<DriverMigrationRunResult> RunPostgresToCassandraTransferAsync(
        IPostgresFactoryWrapper postgresFactoryWrapper,
        ICassandraFactoryWrapper cassandraFactoryWrapper,
        IReadOnlyList<string> tableNames)
    {
        var orchestrator = new UniversalDataTransferOrchestrator();
        long totalRowsWritten = ZeroRows;
        var resolvedSortColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string tableName in tableNames)
        {
            string safeTableName = SqlIdentifierValidator.EnsureValidIdentifier(tableName, nameof(tableName));
            string sortColumn = SqlIdentifierValidator.EnsureValidIdentifier(
                await ResolveBestSortColumnAsync(postgresFactoryWrapper, safeTableName),
                nameof(sortColumn));
            resolvedSortColumns[safeTableName] = sortColumn;

            var transferOptions = new DataTransferOptions
            {
                SourceTable = safeTableName,
                TargetTable = safeTableName,
                SortColumn = sortColumn,
                PageSize = DataTransferOptions.DefaultPageSize,
                Action = ERepositoryAction.Merge
            };

            DataTransferReport report = await orchestrator.TransferAsync(
                postgresFactoryWrapper,
                cassandraFactoryWrapper,
                transferOptions);

            if (!report.IsSuccess)
            {
                return new DriverMigrationRunResult(
                    Succeeded: false,
                    TotalRowsWritten: (int)Math.Min(totalRowsWritten, int.MaxValue),
                    ErrorMessage: report.ErrorMessage ?? $"Failed to transfer table '{safeTableName}'.",
                    ResolvedSortColumns: resolvedSortColumns);
            }

            totalRowsWritten += report.TotalRowsWritten;
        }

        return new DriverMigrationRunResult(
            Succeeded: true,
            TotalRowsWritten: (int)Math.Min(totalRowsWritten, int.MaxValue),
            ErrorMessage: null,
            ResolvedSortColumns: resolvedSortColumns);
    }

    private static async Task<string> ResolveBestSortColumnAsync(
        IPostgresFactoryWrapper postgresFactoryWrapper,
        string tableName)
    {
        string safeTableName = SqlIdentifierValidator.EnsureValidIdentifier(tableName, nameof(tableName));

        const string metaQuery = @"
            SELECT column_name
            FROM information_schema.key_column_usage
            WHERE table_name = @tableName AND constraint_name LIKE '%pkey%'
            UNION ALL
            SELECT column_name
            FROM information_schema.columns
            WHERE table_name = @tableName
            LIMIT 1";

        var result = await postgresFactoryWrapper.Execute(new NpOnDbExecuteCommand
        {
            CommandText = metaQuery,
            ExecType = EExecType.Query,
            Parameters = [new NpOnDbCommandParam("tableName", safeTableName)]
        });

        if (result is not INpOnTableWrapper tableWrapper ||
            tableWrapper.RowWrappers is not { Count: > ZeroRows })
        {
            return PostgresDefaultSortColumn;
        }

        string? indexKey = tableWrapper.RowWrappers.First().Value?.GetRowWrapper()[IndexColumnKey].ValueAsObject
            .AsDefaultString();

        return SqlIdentifierValidator.IsValidIdentifier(indexKey)
            ? indexKey!
            : PostgresDefaultSortColumn;
    }

    private sealed record DriverMigrationRunResult(
        bool Succeeded,
        int TotalRowsWritten,
        string? ErrorMessage,
        IReadOnlyDictionary<string, string> ResolvedSortColumns);

    private sealed class StubPostgresSourceWrapper(int rowsPerTable, string? resolvedPkColumn) : IPostgresFactoryWrapper
    {
        public string? FactoryOptionCode => "test-pg-migration";
        public EDb GetDbType() => EDb.Postgres;
        public Task<INpOnWrapperResult?> BinaryCopy(string tableName, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows, IReadOnlyList<NpgsqlDbType>? columnTypes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
        {
            if (npOnExecuteCommand.CommandText.Contains("information_schema.key_column_usage", StringComparison.OrdinalIgnoreCase))
            {
                object[][] rows = string.IsNullOrEmpty(resolvedPkColumn)
                    ? []
                    : [[resolvedPkColumn]];
                return Task.FromResult<INpOnWrapperResult?>(
                    new InMemoryDriverTableResult([IndexColumnKey], rows, [IndexColumnKey]));
            }

            throw new NotImplementedException($"Unexpected Postgres Execute query: {npOnExecuteCommand.CommandText}");
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string sql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            string tableName =
                sql.Contains("\"acc_srv_account_address\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_address" :
                sql.Contains("\"acc_srv_account_login\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_login" :
                "acc_srv_account";

            var rows = new object[rowsPerTable][];
            for (int i = 0; i < rowsPerTable; i++)
            {
                rows[i] = [Guid.CreateVersion7(), tableName, i + 1];
            }

            return Task.FromResult<INpOnWrapperResult?>(
                new InMemoryDriverTableResult(["id", "table_tag", "status"], rows, ["id"]));
        }

        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class StubCassandraTargetWrapper(string? failOnTable = null) : ICassandraFactoryWrapper
    {
        public int TransferredRowCount { get; private set; }
        public List<string> TransferredTables { get; } = [];

        public string? FactoryOptionCode => "test-cass-migration";
        public EDb GetDbType() => EDb.Cassandra;
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string cql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            var res = new NpOnWrapperResult();
            if (!string.IsNullOrEmpty(failOnTable) && cql.Contains(failOnTable, StringComparison.OrdinalIgnoreCase))
            {
                res.SetFail($"Simulated failure on {failOnTable}");
                return Task.FromResult<INpOnWrapperResult?>(res);
            }

            if (cql.Contains("INSERT INTO ", StringComparison.OrdinalIgnoreCase))
            {
                int start = cql.IndexOf("INSERT INTO ", StringComparison.OrdinalIgnoreCase) + "INSERT INTO ".Length;
                int end = cql.IndexOfAny([' ', '('], start);
                string table = end > start ? cql[start..end].Trim() : "unknown";
                TransferredTables.Add(table);
                TransferredRowCount++;
            }

            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class InMemoryDriverTableResult : NpOnWrapperResult, INpOnTableWrapper
    {
        private readonly Dictionary<string, int> _nameToIndexMap;
        private readonly List<object[]> _rawData;
        private readonly object?[] _flatData;
        private readonly IReadOnlyDictionary<int, INpOnRowWrapper?> _rowWrappers;
        private readonly INpOnCollectionWrapper _collectionWrappers;
        private readonly IReadOnlyList<string> _primaryKeyColumns;

        public InMemoryDriverTableResult(string[] columns, object[][] rows, string[] primaryKeys)
        {
            _nameToIndexMap = new Dictionary<string, int>(columns.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < columns.Length; i++)
                _nameToIndexMap[columns[i]] = i;

            _rawData = rows.Select(r => (object[])r.Clone()).ToList();
            _flatData = new object?[rows.Length * columns.Length];
            var rowDict = new Dictionary<int, INpOnRowWrapper?>(rows.Length);

            for (int r = 0; r < rows.Length; r++)
            {
                var cellDict = new Dictionary<string, INpOnCell>(columns.Length, StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < columns.Length; c++)
                {
                    object? val = rows[r][c];
                    _flatData[r * columns.Length + c] = val;
                    cellDict[columns[c]] = new InMemoryCell(val, val?.GetType() ?? typeof(object), primaryKeys.Contains(columns[c], StringComparer.OrdinalIgnoreCase));
                }
                rowDict[r] = new InMemoryRowWrapper(cellDict);
            }

            _rowWrappers = rowDict;
            _collectionWrappers = new InMemoryCollectionWrapper(columns);
            _primaryKeyColumns = primaryKeys;
            SetSuccess();
        }

        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rowWrappers;
        public INpOnCollectionWrapper CollectionWrappers => _collectionWrappers;
        public IReadOnlyDictionary<string, int>? NameToIndexMap => _nameToIndexMap;
        public IReadOnlyList<object[]>? RawData => _rawData;
        public IReadOnlyList<string>? PrimaryKeyColumns => _primaryKeyColumns;
        public object?[]? FlatData => _flatData;
        public int RowCount => _rawData.Count;
        public int ColCount => _nameToIndexMap.Count;

        private sealed class InMemoryRowWrapper(IReadOnlyDictionary<string, INpOnCell> cells) : INpOnRowWrapper
        {
            public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => cells;
        }

        private sealed class InMemoryCollectionWrapper(string[] columns) : INpOnCollectionWrapper
        {
            public IEnumerable<string> Keys => columns;
            public IReadOnlyDictionary<int, INpOnColumnWrapper?> GetColumnWrapperByIndexes(int[] indexes) => new Dictionary<int, INpOnColumnWrapper?>();
            public IReadOnlyDictionary<string, INpOnColumnWrapper?> GetColumnWrapperByColumnNames(string[]? columnNames = null) => new Dictionary<string, INpOnColumnWrapper?>();
        }

        private sealed class InMemoryCell(object? value, Type valueType, bool isPrimaryKey) : INpOnCell
        {
            public object? ValueAsObject => value;
            public Type ValueType => valueType;
            public System.Data.DbType DbType => System.Data.DbType.Object;
            public string SourceTypeName => valueType.Name;
            public bool IsPrimaryKey => isPrimaryKey;
        }
    }
}
