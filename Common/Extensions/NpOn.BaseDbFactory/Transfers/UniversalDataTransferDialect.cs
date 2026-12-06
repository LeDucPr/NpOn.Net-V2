using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transfers;

namespace Common.Extensions.NpOn.BaseDbFactory.Transfers;

/// <summary>
/// Dialect translator for Hub-and-Spoke Universal Cross-DB Data Transfers.
/// Validates all dynamic table and column identifiers through <see cref="SqlIdentifierValidator"/>
/// to prevent SQL/CQL/Cypher injection (CWE-89).
/// </summary>
public static class UniversalDataTransferDialect
{
    private const int MinimumPageSize = 1;
    private const int MinimumOffset = 0;
    private const int EmptyCount = 0;
    private const int FirstIndex = 0;
    private const int MaxParametersPerBatchCommand = 500;
    private const long SqliteBoolTrue = 1L;
    private const long SqliteBoolFalse = 0L;
    private const int MongoSortAscending = 1;
    private const string DefaultColumnKeySeparator = "|";

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false
    };

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) BuildReadPageCommand(
        EDb sourceDb,
        string safeTable,
        string? safeSortColumn,
        object? lastCursor,
        int pageSize,
        int pageOffset)
    {
        if (!sourceDb.GetTransferCapability().HasFlag(ETransferCapability.ReadTabular))
            throw new NotSupportedException($"Database '{sourceDb}' does not support tabular read transfer.");

        string table = SqlIdentifierValidator.EnsureValidIdentifier(safeTable, nameof(safeTable));
        string? sortCol = string.IsNullOrWhiteSpace(safeSortColumn)
            ? null
            : SqlIdentifierValidator.EnsureValidIdentifier(safeSortColumn, nameof(safeSortColumn));
        int validPageSize = Math.Max(MinimumPageSize, pageSize);
        int validOffset = Math.Max(MinimumOffset, pageOffset);
        var parameters = new List<INpOnDbCommandParam>();

        switch (sourceDb)
        {
            case EDb.Postgres:
            case EDb.YugaBytePg:
            case EDb.Sqlite:
            {
                string quotedTable = QuoteDouble(table);
                if (sortCol != null)
                {
                    string quotedSort = QuoteDouble(sortCol);
                    parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                    if (lastCursor != null)
                    {
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(sourceDb, lastCursor, flattenNestedObjects: true)));
                        return ($"SELECT * FROM {quotedTable} WHERE {quotedSort} > @lastId ORDER BY {quotedSort} ASC LIMIT @pageSize", parameters);
                    }

                    return ($"SELECT * FROM {quotedTable} ORDER BY {quotedSort} ASC LIMIT @pageSize", parameters);
                }

                parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                parameters.Add(new NpOnDbCommandParam("offset", validOffset));
                return ($"SELECT * FROM {quotedTable} LIMIT @pageSize OFFSET @offset", parameters);
            }

            case EDb.DuckDb:
            {
                string quotedTable = QuoteDouble(table);
                if (sortCol != null)
                {
                    string quotedSort = QuoteDouble(sortCol);
                    parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                    if (lastCursor != null)
                    {
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(EDb.DuckDb, lastCursor, flattenNestedObjects: true)));
                        return ($"SELECT * FROM {quotedTable} WHERE {quotedSort} > $lastId ORDER BY {quotedSort} ASC LIMIT $pageSize", parameters);
                    }

                    return ($"SELECT * FROM {quotedTable} ORDER BY {quotedSort} ASC LIMIT $pageSize", parameters);
                }

                parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                parameters.Add(new NpOnDbCommandParam("offset", validOffset));
                return ($"SELECT * FROM {quotedTable} LIMIT $pageSize OFFSET $offset", parameters);
            }

            case EDb.Mssql:
            {
                string quotedTable = QuoteBracket(table);
                if (sortCol != null)
                {
                    string quotedSort = QuoteBracket(sortCol);
                    parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                    if (lastCursor != null)
                    {
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(EDb.Mssql, lastCursor, flattenNestedObjects: true)));
                        return ($"SELECT TOP (@pageSize) * FROM {quotedTable} WHERE {quotedSort} > @lastId ORDER BY {quotedSort} ASC", parameters);
                    }

                    return ($"SELECT TOP (@pageSize) * FROM {quotedTable} ORDER BY {quotedSort} ASC", parameters);
                }

                parameters.Add(new NpOnDbCommandParam("offset", validOffset));
                parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                return ($"SELECT * FROM {quotedTable} ORDER BY (SELECT NULL) OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY", parameters);
            }

            case EDb.MySql:
            {
                string quotedTable = QuoteBacktick(table);
                if (sortCol != null)
                {
                    string quotedSort = QuoteBacktick(sortCol);
                    parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                    if (lastCursor != null)
                    {
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(EDb.MySql, lastCursor, flattenNestedObjects: true)));
                        return ($"SELECT * FROM {quotedTable} WHERE {quotedSort} > @lastId ORDER BY {quotedSort} ASC LIMIT @pageSize", parameters);
                    }

                    return ($"SELECT * FROM {quotedTable} ORDER BY {quotedSort} ASC LIMIT @pageSize", parameters);
                }

                parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                parameters.Add(new NpOnDbCommandParam("offset", validOffset));
                return ($"SELECT * FROM {quotedTable} LIMIT @pageSize OFFSET @offset", parameters);
            }

            case EDb.ClickHouse:
            {
                if (sortCol != null)
                {
                    if (lastCursor != null)
                    {
                        string chType = ResolveClickHouseParameterType(lastCursor);
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(EDb.ClickHouse, lastCursor, flattenNestedObjects: true)));
                        return ($"SELECT * FROM {table} WHERE {sortCol} > {{lastId:{chType}}} ORDER BY {sortCol} ASC LIMIT {validPageSize}", parameters);
                    }

                    return ($"SELECT * FROM {table} ORDER BY {sortCol} ASC LIMIT {validPageSize}", parameters);
                }

                return ($"SELECT * FROM {table} LIMIT {validPageSize} OFFSET {validOffset}", parameters);
            }

            case EDb.Cassandra:
            case EDb.ScyllaDb:
            {
                if (sortCol != null && lastCursor != null)
                {
                    parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(sourceDb, lastCursor, flattenNestedObjects: true)));
                    return ($"SELECT * FROM {table} WHERE token({sortCol}) > token(?) LIMIT {validPageSize}", parameters);
                }

                return ($"SELECT * FROM {table} LIMIT {validPageSize}", parameters);
            }

            case EDb.MongoDb:
            {
                var payload = new Dictionary<string, object?>
                {
                    ["operation"] = "find",
                    ["collection"] = table,
                    ["filter"] = sortCol != null && lastCursor != null
                        ? new Dictionary<string, object?> { [sortCol] = new Dictionary<string, object?> { ["$gt"] = lastCursor } }
                        : new Dictionary<string, object?>(),
                    ["sort"] = sortCol != null
                        ? new Dictionary<string, int> { [sortCol] = MongoSortAscending }
                        : new Dictionary<string, int>(),
                    ["skip"] = sortCol == null ? validOffset : MinimumOffset,
                    ["limit"] = validPageSize
                };
                return (JsonSerializer.Serialize(payload, CompactJsonOptions), parameters);
            }

            case EDb.ElasticSearch:
            {
                var query = sortCol != null && lastCursor != null
                    ? new Dictionary<string, object?>
                    {
                        ["range"] = new Dictionary<string, object?>
                        {
                            [sortCol] = new Dictionary<string, object?> { ["gt"] = lastCursor }
                        }
                    }
                    : new Dictionary<string, object?>
                    {
                        ["match_all"] = new Dictionary<string, object?>()
                    };

                var payload = new Dictionary<string, object?>
                {
                    ["operation"] = "search",
                    ["index"] = table,
                    ["from"] = sortCol == null ? validOffset : MinimumOffset,
                    ["size"] = validPageSize,
                    ["sort"] = sortCol != null
                        ? new object[] { new Dictionary<string, string> { [sortCol] = "asc" } }
                        : Array.Empty<object>(),
                    ["query"] = query
                };
                return (JsonSerializer.Serialize(payload, CompactJsonOptions), parameters);
            }

            case EDb.Redis:
            {
                var payload = new Dictionary<string, object?>
                {
                    ["operation"] = "SCAN_HASH",
                    ["pattern"] = $"{table}:*",
                    ["cursor"] = lastCursor ?? validOffset,
                    ["count"] = validPageSize
                };
                return (JsonSerializer.Serialize(payload, CompactJsonOptions), parameters);
            }

            case EDb.Neo4J:
            {
                if (sortCol != null)
                {
                    parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                    if (lastCursor != null)
                    {
                        parameters.Add(new NpOnDbCommandParam("lastId", NormalizeValueForTarget(EDb.Neo4J, lastCursor, flattenNestedObjects: true)));
                        return ($"MATCH (n:{table}) WHERE n.{sortCol} > $lastId RETURN n ORDER BY n.{sortCol} ASC LIMIT $pageSize", parameters);
                    }

                    return ($"MATCH (n:{table}) RETURN n ORDER BY n.{sortCol} ASC LIMIT $pageSize", parameters);
                }

                parameters.Add(new NpOnDbCommandParam("offset", validOffset));
                parameters.Add(new NpOnDbCommandParam("pageSize", validPageSize));
                return ($"MATCH (n:{table}) RETURN n SKIP $offset LIMIT $pageSize", parameters);
            }

            case EDb.MinIo:
            {
                var payload = new Dictionary<string, object?>
                {
                    ["operation"] = "READ_NDJSON",
                    ["bucket"] = table,
                    ["prefix"] = $"{table}/",
                    ["offset"] = validOffset,
                    ["limit"] = validPageSize
                };
                if (sortCol != null)
                    payload["sortColumn"] = sortCol;
                if (lastCursor != null)
                    payload["cursor"] = lastCursor;
                return (JsonSerializer.Serialize(payload, CompactJsonOptions), parameters);
            }

            default:
                throw new NotSupportedException($"Database '{sourceDb}' does not support tabular read transfer.");
        }
    }

    public static string? BuildCreateTableDdl(
        EDb targetDb,
        string safeTable,
        IReadOnlyList<DataTransferColumnSchema> columns)
    {
        string table = SqlIdentifierValidator.EnsureValidIdentifier(safeTable, nameof(safeTable));
        if (columns == null || columns.Count == EmptyCount)
            return null;

        var validatedColumns = new List<DataTransferColumnSchema>(columns.Count);
        foreach (var col in columns)
        {
            string safeCol = SqlIdentifierValidator.EnsureValidIdentifier(col.Name, nameof(columns));
            validatedColumns.Add(col with { Name = safeCol });
        }

        if (!targetDb.GetTransferCapability().HasFlag(ETransferCapability.AutoSchemaDdl))
            return null;

        var pkColumns = validatedColumns.Where(c => c.IsPrimaryKey).Select(c => c.Name).ToList();

        return targetDb switch
        {
            EDb.Postgres or EDb.YugaBytePg => BuildStandardCreateTableDdl(
                $"CREATE TABLE IF NOT EXISTS {QuoteDouble(table)}",
                validatedColumns,
                pkColumns,
                QuoteDouble,
                MapPostgresType),

            EDb.Sqlite => BuildStandardCreateTableDdl(
                $"CREATE TABLE IF NOT EXISTS {QuoteDouble(table)}",
                validatedColumns,
                pkColumns,
                QuoteDouble,
                MapSqliteType),

            EDb.DuckDb => BuildStandardCreateTableDdl(
                $"CREATE TABLE IF NOT EXISTS {QuoteDouble(table)}",
                validatedColumns,
                pkColumns,
                QuoteDouble,
                MapDuckDbType),

            EDb.Mssql => BuildStandardCreateTableDdl(
                $"IF OBJECT_ID(N'{QuoteBracket(table)}', N'U') IS NULL\nCREATE TABLE {QuoteBracket(table)}",
                validatedColumns,
                pkColumns,
                QuoteBracket,
                MapMssqlType),

            EDb.MySql => BuildStandardCreateTableDdl(
                $"CREATE TABLE IF NOT EXISTS {QuoteBacktick(table)}",
                validatedColumns,
                pkColumns,
                QuoteBacktick,
                MapMySqlType),

            EDb.ClickHouse => BuildClickHouseCreateTableDdl(table, validatedColumns, pkColumns),

            EDb.Cassandra or EDb.ScyllaDb => BuildCassandraCreateTableDdl(table, validatedColumns, pkColumns),

            _ => null
        };
    }

    public static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildWriteBatchCommands(
        EDb targetDb,
        string safeTable,
        IReadOnlyList<INpOnRowWrapper> rows,
        DataTransferOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!targetDb.GetTransferCapability().HasFlag(ETransferCapability.WriteTabular))
            throw new NotSupportedException($"Database '{targetDb}' does not support tabular write transfer.");

        string table = SqlIdentifierValidator.EnsureValidIdentifier(safeTable, nameof(safeTable));
        var result = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();
        if (rows == null || rows.Count == EmptyCount)
            return result;

        var columnSpec = ResolveColumnSpec(rows, options);
        if (columnSpec.Columns.Count == EmptyCount)
            return result;

        return targetDb switch
        {
            EDb.Postgres or EDb.YugaBytePg or EDb.Sqlite => BuildPostgresOrSqliteWriteCommands(targetDb, table, rows, columnSpec, options),
            EDb.DuckDb => BuildDuckDbWriteCommands(table, rows, columnSpec, options),
            EDb.Mssql => BuildMssqlWriteCommands(table, rows, columnSpec, options),
            EDb.MySql => BuildMySqlWriteCommands(table, rows, columnSpec, options),
            EDb.ClickHouse => BuildClickHouseWriteCommands(table, rows, columnSpec, options),
            EDb.Cassandra or EDb.ScyllaDb => BuildCassandraWriteCommands(targetDb, table, rows, columnSpec, options),
            EDb.MongoDb => BuildMongoWriteCommands(table, rows, columnSpec, options),
            EDb.ElasticSearch => BuildElasticWriteCommands(table, rows, columnSpec, options),
            EDb.Redis => BuildRedisWriteCommands(table, rows, columnSpec, options),
            EDb.Neo4J => BuildNeo4JWriteCommands(table, rows, columnSpec, options),
            EDb.MinIo => BuildMinIoWriteCommands(table, rows, columnSpec, options),
            _ => throw new NotSupportedException($"Database '{targetDb}' does not support tabular write transfer.")
        };
    }

    public static object? NormalizeValueForTarget(EDb targetDb, object? raw, bool flattenNestedObjects)
    {
        if (raw == null || raw == DBNull.Value)
            return null;

        if (raw is Enum enumValue)
            return Convert.ToInt64(enumValue, CultureInfo.InvariantCulture);

        if (targetDb == EDb.Sqlite)
        {
            return raw switch
            {
                bool b => b ? SqliteBoolTrue : SqliteBoolFalse,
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
                DateTime dt => NormalizeUtcDateTime(dt).ToString("O", CultureInfo.InvariantCulture),
                DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
                DateOnly dOnly => dOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TimeOnly tOnly => tOnly.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
                TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture),
                byte[] bytes => bytes,
                BigInteger bi => bi.ToString(CultureInfo.InvariantCulture),
                _ => flattenNestedObjects ? JsonSerializer.Serialize(raw, CompactJsonOptions) : raw.ToString()
            };
        }

        if (targetDb == EDb.DuckDb)
        {
            return raw switch
            {
                DateTime dt => NormalizeUtcDateTime(dt),
                DateTimeOffset dto => dto.UtcDateTime,
                char c => c.ToString(),
                _ when IsScalarOrBinary(raw) => raw,
                _ => flattenNestedObjects ? JsonSerializer.Serialize(raw, CompactJsonOptions) : raw
            };
        }

        return raw switch
        {
            char c => c.ToString(),
            _ when IsScalarOrBinary(raw) => raw,
            _ => flattenNestedObjects ? JsonSerializer.Serialize(raw, CompactJsonOptions) : raw
        };
    }

    #region Write Builders

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildPostgresOrSqliteWriteCommands(
        EDb targetDb,
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        bool useUpsert = options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount;
        string quotedTable = QuoteDouble(table);
        string quotedCols = string.Join(", ", spec.Columns.Select(c => QuoteDouble(c.TargetName)));
        string conflictSuffix = string.Empty;

        if (useUpsert)
        {
            string pkList = string.Join(", ", spec.PrimaryKeys.Select(QuoteDouble));
            var nonPkCols = spec.Columns
                .Where(c => !spec.PrimaryKeySet.Contains(c.TargetName))
                .ToList();

            conflictSuffix = nonPkCols.Count > EmptyCount
                ? $" ON CONFLICT ({pkList}) DO UPDATE SET {string.Join(", ", nonPkCols.Select(c => $"{QuoteDouble(c.TargetName)} = excluded.{QuoteDouble(c.TargetName)}"))}"
                : $" ON CONFLICT ({pkList}) DO NOTHING";
        }

        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();
        int maxRowsPerChunk = Math.Max(MinimumPageSize, MaxParametersPerBatchCommand / spec.Columns.Count);
        var chunks = ChunkRows(rows, maxRowsPerChunk, useUpsert ? spec : null);

        foreach (var chunk in chunks)
        {
            var sb = new StringBuilder();
            var parameters = new List<INpOnDbCommandParam>(chunk.Count * spec.Columns.Count);
            sb.Append($"INSERT INTO {quotedTable} ({quotedCols}) VALUES ");

            int paramIndex = FirstIndex;
            for (int r = FirstIndex; r < chunk.Count; r++)
            {
                if (r > FirstIndex) sb.Append(", ");
                sb.Append('(');
                var cells = chunk[r].GetRowWrapper();
                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    if (c > FirstIndex) sb.Append(", ");
                    string paramName = $"p{paramIndex++}";
                    sb.Append('@').Append(paramName);
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(targetDb, rawVal, options.FlattenNestedObjects);
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }
                sb.Append(')');
            }

            sb.Append(conflictSuffix);
            commands.Add((sb.ToString(), parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildDuckDbWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        bool useUpsert = options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount;
        string quotedTable = QuoteDouble(table);
        string quotedCols = string.Join(", ", spec.Columns.Select(c => QuoteDouble(c.TargetName)));
        string insertPrefix = useUpsert ? "INSERT OR REPLACE INTO" : "INSERT INTO";

        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();
        int maxRowsPerChunk = Math.Max(MinimumPageSize, MaxParametersPerBatchCommand / spec.Columns.Count);
        var chunks = ChunkRows(rows, maxRowsPerChunk, useUpsert ? spec : null);

        foreach (var chunk in chunks)
        {
            var sb = new StringBuilder();
            var parameters = new List<INpOnDbCommandParam>(chunk.Count * spec.Columns.Count);
            sb.Append($"{insertPrefix} {quotedTable} ({quotedCols}) VALUES ");

            int paramIndex = FirstIndex;
            for (int r = FirstIndex; r < chunk.Count; r++)
            {
                if (r > FirstIndex) sb.Append(", ");
                sb.Append('(');
                var cells = chunk[r].GetRowWrapper();
                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    if (c > FirstIndex) sb.Append(", ");
                    string paramName = $"p{paramIndex++}";
                    sb.Append('$').Append(paramName);
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(EDb.DuckDb, rawVal, options.FlattenNestedObjects);
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }
                sb.Append(')');
            }

            commands.Add((sb.ToString(), parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildMssqlWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        bool useMerge = options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount;
        string quotedTable = QuoteBracket(table);
        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();

        if (useMerge)
        {
            string onClause = string.Join(" AND ", spec.PrimaryKeys.Select(pk => $"target.{QuoteBracket(pk)} = source.{QuoteBracket(pk)}"));
            var nonPkCols = spec.Columns.Where(c => !spec.PrimaryKeySet.Contains(c.TargetName)).ToList();
            string insertCols = string.Join(", ", spec.Columns.Select(c => QuoteBracket(c.TargetName)));
            string insertVals = string.Join(", ", spec.Columns.Select(c => $"source.{QuoteBracket(c.TargetName)}"));

            foreach (var row in rows)
            {
                var cells = row.GetRowWrapper();
                var parameters = new List<INpOnDbCommandParam>(spec.Columns.Count);
                var selectParts = new List<string>(spec.Columns.Count);

                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    string paramName = $"p{c}";
                    selectParts.Add($"@{paramName} AS {QuoteBracket(spec.Columns[c].TargetName)}");
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(EDb.Mssql, rawVal, options.FlattenNestedObjects);
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }

                var sb = new StringBuilder();
                sb.Append($"MERGE INTO {quotedTable} AS target USING (SELECT {string.Join(", ", selectParts)}) AS source ON {onClause}");
                if (nonPkCols.Count > EmptyCount)
                {
                    string updateClause = string.Join(", ", nonPkCols.Select(c => $"target.{QuoteBracket(c.TargetName)} = source.{QuoteBracket(c.TargetName)}"));
                    sb.Append($" WHEN MATCHED THEN UPDATE SET {updateClause}");
                }
                sb.Append($" WHEN NOT MATCHED THEN INSERT ({insertCols}) VALUES ({insertVals});");
                commands.Add((sb.ToString(), parameters));
            }

            return commands;
        }

        string quotedCols = string.Join(", ", spec.Columns.Select(c => QuoteBracket(c.TargetName)));
        int maxRowsPerChunk = Math.Max(MinimumPageSize, MaxParametersPerBatchCommand / spec.Columns.Count);
        var chunks = ChunkRows(rows, maxRowsPerChunk, deduplicateSpec: null);

        foreach (var chunk in chunks)
        {
            var sb = new StringBuilder();
            var parameters = new List<INpOnDbCommandParam>(chunk.Count * spec.Columns.Count);
            sb.Append($"INSERT INTO {quotedTable} ({quotedCols}) VALUES ");

            int paramIndex = FirstIndex;
            for (int r = FirstIndex; r < chunk.Count; r++)
            {
                if (r > FirstIndex) sb.Append(", ");
                sb.Append('(');
                var cells = chunk[r].GetRowWrapper();
                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    if (c > FirstIndex) sb.Append(", ");
                    string paramName = $"p{paramIndex++}";
                    sb.Append('@').Append(paramName);
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(EDb.Mssql, rawVal, options.FlattenNestedObjects);
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }
                sb.Append(')');
            }

            sb.Append(';');
            commands.Add((sb.ToString(), parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildMySqlWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        bool useUpsert = options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount;
        string quotedTable = QuoteBacktick(table);
        string quotedCols = string.Join(", ", spec.Columns.Select(c => QuoteBacktick(c.TargetName)));
        string upsertSuffix = string.Empty;

        if (useUpsert)
        {
            var nonPkCols = spec.Columns.Where(c => !spec.PrimaryKeySet.Contains(c.TargetName)).ToList();
            var updateTargets = nonPkCols.Count > EmptyCount
                ? nonPkCols
                : [spec.Columns[FirstIndex]];
            upsertSuffix = $" ON DUPLICATE KEY UPDATE {string.Join(", ", updateTargets.Select(c => $"{QuoteBacktick(c.TargetName)} = VALUES({QuoteBacktick(c.TargetName)})"))}";
        }

        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();
        int maxRowsPerChunk = Math.Max(MinimumPageSize, MaxParametersPerBatchCommand / spec.Columns.Count);
        var chunks = ChunkRows(rows, maxRowsPerChunk, deduplicateSpec: null);

        foreach (var chunk in chunks)
        {
            var sb = new StringBuilder();
            var parameters = new List<INpOnDbCommandParam>(chunk.Count * spec.Columns.Count);
            sb.Append($"INSERT INTO {quotedTable} ({quotedCols}) VALUES ");

            int paramIndex = FirstIndex;
            for (int r = FirstIndex; r < chunk.Count; r++)
            {
                if (r > FirstIndex) sb.Append(", ");
                sb.Append('(');
                var cells = chunk[r].GetRowWrapper();
                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    if (c > FirstIndex) sb.Append(", ");
                    string paramName = $"p{paramIndex++}";
                    sb.Append('@').Append(paramName);
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(EDb.MySql, rawVal, options.FlattenNestedObjects);
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }
                sb.Append(')');
            }

            sb.Append(upsertSuffix);
            commands.Add((sb.ToString(), parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildClickHouseWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        string colList = string.Join(", ", spec.Columns.Select(c => c.TargetName));
        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>();
        int maxRowsPerChunk = Math.Max(MinimumPageSize, MaxParametersPerBatchCommand / spec.Columns.Count);
        var chunks = ChunkRows(rows, maxRowsPerChunk, deduplicateSpec: null);

        foreach (var chunk in chunks)
        {
            var sb = new StringBuilder();
            var parameters = new List<INpOnDbCommandParam>(chunk.Count * spec.Columns.Count);
            sb.Append($"INSERT INTO {table} ({colList}) VALUES ");

            int paramIndex = FirstIndex;
            for (int r = FirstIndex; r < chunk.Count; r++)
            {
                if (r > FirstIndex) sb.Append(", ");
                sb.Append('(');
                var cells = chunk[r].GetRowWrapper();
                for (int c = FirstIndex; c < spec.Columns.Count; c++)
                {
                    if (c > FirstIndex) sb.Append(", ");
                    string paramName = $"p{paramIndex++}";
                    object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                    object? normVal = NormalizeValueForTarget(EDb.ClickHouse, rawVal, options.FlattenNestedObjects);
                    string chType = ResolveClickHouseParameterType(normVal);
                    sb.Append('{').Append(paramName).Append(':').Append(chType).Append('}');
                    parameters.Add(new NpOnDbCommandParam(paramName, normVal));
                }
                sb.Append(')');
            }

            commands.Add((sb.ToString(), parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildCassandraWriteCommands(
        EDb targetDb,
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        // Individual CQL INSERT per row (native upsert in Cassandra/ScyllaDB, avoiding logged cross-partition BEGIN BATCH).
        string colList = string.Join(", ", spec.Columns.Select(c => c.TargetName));
        string placeholders = string.Join(", ", Enumerable.Repeat("?", spec.Columns.Count));
        string cql = $"INSERT INTO {table} ({colList}) VALUES ({placeholders});";
        var commands = new List<(string CommandText, List<INpOnDbCommandParam> Parameters)>(rows.Count);

        foreach (var row in rows)
        {
            var cells = row.GetRowWrapper();
            var parameters = new List<INpOnDbCommandParam>(spec.Columns.Count);
            for (int c = FirstIndex; c < spec.Columns.Count; c++)
            {
                object? rawVal = TryReadCellValue(cells, spec.Columns[c].SourceName);
                object? normVal = NormalizeValueForTarget(targetDb, rawVal, options.FlattenNestedObjects);
                parameters.Add(new NpOnDbCommandParam($"p{c}", normVal));
            }
            commands.Add((cql, parameters));
        }

        return commands;
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildMongoWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        var docs = BuildDocumentList(EDb.MongoDb, rows, spec, options.FlattenNestedObjects);
        var payload = new Dictionary<string, object?>
        {
            ["collection"] = table,
            ["operation"] = options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount
                ? "bulkUpsert"
                : "insertMany",
            ["primaryKeys"] = spec.PrimaryKeys,
            ["documents"] = docs
        };

        return [(JsonSerializer.Serialize(payload, CompactJsonOptions), new List<INpOnDbCommandParam>())];
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildElasticWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        var sb = new StringBuilder();
        var docs = BuildDocumentList(EDb.ElasticSearch, rows, spec, options.FlattenNestedObjects);

        for (int i = FirstIndex; i < docs.Count; i++)
        {
            var doc = docs[i];
            var indexMeta = new Dictionary<string, object?> { ["_index"] = table };
            if (spec.PrimaryKeys.Count > EmptyCount)
            {
                string? compositeId = BuildCompositeKeyValue(doc, spec.PrimaryKeys);
                if (!string.IsNullOrEmpty(compositeId))
                    indexMeta["_id"] = compositeId;
            }

            var actionLine = new Dictionary<string, object?> { ["index"] = indexMeta };
            sb.Append(JsonSerializer.Serialize(actionLine, CompactJsonOptions)).Append('\n');
            sb.Append(JsonSerializer.Serialize(doc, CompactJsonOptions)).Append('\n');
        }

        return [(sb.ToString(), new List<INpOnDbCommandParam>())];
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildRedisWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        var docs = BuildDocumentList(EDb.Redis, rows, spec, options.FlattenNestedObjects);
        var entries = new List<Dictionary<string, object?>>(docs.Count);

        for (int i = FirstIndex; i < docs.Count; i++)
        {
            var doc = docs[i];
            string keySuffix = spec.PrimaryKeys.Count > EmptyCount
                ? BuildCompositeKeyValue(doc, spec.PrimaryKeys) ?? i.ToString(CultureInfo.InvariantCulture)
                : i.ToString(CultureInfo.InvariantCulture);

            string redisKey = $"{table}:{keySuffix}";
            entries.Add(new Dictionary<string, object?>
            {
                ["command"] = $"HSET {redisKey}",
                ["key"] = redisKey,
                ["fields"] = doc
            });
        }

        var payload = new Dictionary<string, object?>
        {
            ["operation"] = "HSET_BATCH",
            ["prefix"] = table,
            ["entries"] = entries
        };

        return [(JsonSerializer.Serialize(payload, CompactJsonOptions), new List<INpOnDbCommandParam>())];
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildNeo4JWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        var docs = BuildDocumentList(EDb.Neo4J, rows, spec, options.FlattenNestedObjects);
        string cypher;
        if (options.Action == ERepositoryAction.Merge && spec.PrimaryKeys.Count > EmptyCount)
        {
            string matchProps = string.Join(", ", spec.PrimaryKeys.Select(pk => $"{pk}: row.{pk}"));
            cypher = $"UNWIND $rows AS row MERGE (n:{table} {{ {matchProps} }}) SET n += row";
        }
        else
        {
            cypher = $"UNWIND $rows AS row CREATE (n:{table}) SET n = row";
        }

        var parameters = new List<INpOnDbCommandParam>
        {
            new NpOnDbCommandParam("rows", docs)
        };

        return [(cypher, parameters)];
    }

    private static List<(string CommandText, List<INpOnDbCommandParam> Parameters)> BuildMinIoWriteCommands(
        string table,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        DataTransferOptions options)
    {
        var docs = BuildDocumentList(EDb.MinIo, rows, spec, options.FlattenNestedObjects);
        var sb = new StringBuilder();
        foreach (var doc in docs)
            sb.Append(JsonSerializer.Serialize(doc, CompactJsonOptions)).Append('\n');

        return [(sb.ToString(), new List<INpOnDbCommandParam>())];
    }

    #endregion

    #region DDL Type Mappings

    private static string BuildStandardCreateTableDdl(
        string header,
        IReadOnlyList<DataTransferColumnSchema> columns,
        IReadOnlyList<string> pkColumns,
        Func<string, string> quoter,
        Func<Type, bool, string> typeMapper)
    {
        var definitions = new List<string>(columns.Count + (pkColumns.Count > EmptyCount ? MinimumPageSize : EmptyCount));
        foreach (var col in columns)
        {
            string sqlType = typeMapper(col.ClrType, col.IsPrimaryKey);
            string nullability = col.IsPrimaryKey || !col.IsNullable ? " NOT NULL" : string.Empty;
            definitions.Add($"    {quoter(col.Name)} {sqlType}{nullability}");
        }

        if (pkColumns.Count > EmptyCount)
            definitions.Add($"    PRIMARY KEY ({string.Join(", ", pkColumns.Select(quoter))})");

        return $"{header} (\n{string.Join(",\n", definitions)}\n);";
    }

    private static string BuildClickHouseCreateTableDdl(
        string table,
        IReadOnlyList<DataTransferColumnSchema> columns,
        IReadOnlyList<string> pkColumns)
    {
        var orderByCols = pkColumns.Count > EmptyCount
            ? pkColumns
            : [columns[FirstIndex].Name];
        var orderBySet = new HashSet<string>(orderByCols, StringComparer.OrdinalIgnoreCase);

        var definitions = new List<string>(columns.Count);
        foreach (var col in columns)
        {
            string baseType = MapClickHouseType(col.ClrType);
            bool forceNotNull = col.IsPrimaryKey || !col.IsNullable || orderBySet.Contains(col.Name);
            string effectiveType = forceNotNull ? baseType : $"Nullable({baseType})";
            definitions.Add($"    {col.Name} {effectiveType}");
        }

        return $"CREATE TABLE IF NOT EXISTS {table} (\n{string.Join(",\n", definitions)}\n) ENGINE = ReplacingMergeTree()\nORDER BY ({string.Join(", ", orderByCols)});";
    }

    private static string BuildCassandraCreateTableDdl(
        string table,
        IReadOnlyList<DataTransferColumnSchema> columns,
        IReadOnlyList<string> pkColumns)
    {
        var effectivePks = pkColumns.Count > EmptyCount
            ? pkColumns
            : [columns[FirstIndex].Name];

        var definitions = new List<string>(columns.Count + MinimumPageSize);
        foreach (var col in columns)
            definitions.Add($"    {col.Name} {MapCassandraType(col.ClrType)}");

        definitions.Add($"    PRIMARY KEY ({string.Join(", ", effectivePks)})");
        return $"CREATE TABLE IF NOT EXISTS {table} (\n{string.Join(",\n", definitions)}\n);";
    }

    private static Type UnwrapType(Type type)
    {
        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        return unwrapped.IsEnum ? Enum.GetUnderlyingType(unwrapped) : unwrapped;
    }

    private static string MapPostgresType(Type clrType, bool isPrimaryKey)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "UUID";
        if (t == typeof(bool)) return "BOOLEAN";
        if (t == typeof(sbyte) || t == typeof(byte) || t == typeof(short)) return "SMALLINT";
        if (t == typeof(ushort) || t == typeof(int)) return "INTEGER";
        if (t == typeof(uint) || t == typeof(long)) return "BIGINT";
        if (t == typeof(ulong)) return "NUMERIC(20, 0)";
        if (t == typeof(float)) return "REAL";
        if (t == typeof(double)) return "DOUBLE PRECISION";
        if (t == typeof(decimal)) return "NUMERIC(18, 6)";
        if (t == typeof(BigInteger)) return "NUMERIC";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "TIMESTAMPTZ";
        if (t == typeof(DateOnly)) return "DATE";
        if (t == typeof(TimeOnly)) return "TIME";
        if (t == typeof(TimeSpan)) return "INTERVAL";
        if (t == typeof(byte[])) return "BYTEA";
        if (t == typeof(string) || t == typeof(char)) return "TEXT";
        return isPrimaryKey ? "TEXT" : "JSONB";
    }

    private static string MapSqliteType(Type clrType, bool isPrimaryKey)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(bool) || t == typeof(sbyte) || t == typeof(byte) || t == typeof(short)
            || t == typeof(ushort) || t == typeof(int) || t == typeof(uint) || t == typeof(long))
            return "INTEGER";
        if (t == typeof(float) || t == typeof(double)) return "REAL";
        if (t == typeof(byte[])) return "BLOB";
        return "TEXT";
    }

    private static string MapDuckDbType(Type clrType, bool isPrimaryKey)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "UUID";
        if (t == typeof(bool)) return "BOOLEAN";
        if (t == typeof(sbyte)) return "TINYINT";
        if (t == typeof(byte)) return "UTINYINT";
        if (t == typeof(short)) return "SMALLINT";
        if (t == typeof(ushort)) return "USMALLINT";
        if (t == typeof(int)) return "INTEGER";
        if (t == typeof(uint)) return "UINTEGER";
        if (t == typeof(long)) return "BIGINT";
        if (t == typeof(ulong)) return "UBIGINT";
        if (t == typeof(float)) return "FLOAT";
        if (t == typeof(double)) return "DOUBLE";
        if (t == typeof(decimal)) return "DECIMAL(18, 6)";
        if (t == typeof(BigInteger)) return "HUGEINT";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "TIMESTAMP";
        if (t == typeof(DateOnly)) return "DATE";
        if (t == typeof(TimeOnly)) return "TIME";
        if (t == typeof(TimeSpan)) return "INTERVAL";
        if (t == typeof(byte[])) return "BLOB";
        return "VARCHAR";
    }

    private static string MapMssqlType(Type clrType, bool isPrimaryKey)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "UNIQUEIDENTIFIER";
        if (t == typeof(bool)) return "BIT";
        if (t == typeof(byte)) return "TINYINT";
        if (t == typeof(sbyte) || t == typeof(short)) return "SMALLINT";
        if (t == typeof(ushort) || t == typeof(int)) return "INT";
        if (t == typeof(uint) || t == typeof(long)) return "BIGINT";
        if (t == typeof(ulong)) return "DECIMAL(20, 0)";
        if (t == typeof(float)) return "REAL";
        if (t == typeof(double)) return "FLOAT";
        if (t == typeof(decimal)) return "DECIMAL(18, 6)";
        if (t == typeof(BigInteger)) return "DECIMAL(38, 0)";
        if (t == typeof(DateTime)) return "DATETIME2";
        if (t == typeof(DateTimeOffset)) return "DATETIMEOFFSET";
        if (t == typeof(DateOnly)) return "DATE";
        if (t == typeof(TimeOnly)) return "TIME";
        if (t == typeof(TimeSpan)) return "BIGINT";
        if (t == typeof(byte[])) return isPrimaryKey ? "VARBINARY(900)" : "VARBINARY(MAX)";
        return isPrimaryKey ? "NVARCHAR(450)" : "NVARCHAR(MAX)";
    }

    private static string MapMySqlType(Type clrType, bool isPrimaryKey)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "CHAR(36)";
        if (t == typeof(bool)) return "TINYINT(1)";
        if (t == typeof(sbyte)) return "TINYINT";
        if (t == typeof(byte)) return "TINYINT UNSIGNED";
        if (t == typeof(short)) return "SMALLINT";
        if (t == typeof(ushort)) return "SMALLINT UNSIGNED";
        if (t == typeof(int)) return "INT";
        if (t == typeof(uint)) return "INT UNSIGNED";
        if (t == typeof(long)) return "BIGINT";
        if (t == typeof(ulong)) return "BIGINT UNSIGNED";
        if (t == typeof(float)) return "FLOAT";
        if (t == typeof(double)) return "DOUBLE";
        if (t == typeof(decimal)) return "DECIMAL(18, 6)";
        if (t == typeof(BigInteger)) return "DECIMAL(65, 0)";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "DATETIME(6)";
        if (t == typeof(DateOnly)) return "DATE";
        if (t == typeof(TimeOnly)) return "TIME(6)";
        if (t == typeof(TimeSpan)) return "BIGINT";
        if (t == typeof(byte[])) return isPrimaryKey ? "VARBINARY(255)" : "LONGBLOB";
        if (t == typeof(string) || t == typeof(char)) return isPrimaryKey ? "VARCHAR(255)" : "TEXT";
        return isPrimaryKey ? "VARCHAR(255)" : "JSON";
    }

    private static string MapClickHouseType(Type clrType)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "UUID";
        if (t == typeof(bool)) return "Bool";
        if (t == typeof(sbyte)) return "Int8";
        if (t == typeof(byte)) return "UInt8";
        if (t == typeof(short)) return "Int16";
        if (t == typeof(ushort)) return "UInt16";
        if (t == typeof(int)) return "Int32";
        if (t == typeof(uint)) return "UInt32";
        if (t == typeof(long)) return "Int64";
        if (t == typeof(ulong)) return "UInt64";
        if (t == typeof(float)) return "Float32";
        if (t == typeof(double)) return "Float64";
        if (t == typeof(decimal)) return "Decimal(18, 6)";
        if (t == typeof(BigInteger)) return "Int128";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "DateTime64(6)";
        if (t == typeof(DateOnly)) return "Date32";
        if (t == typeof(TimeSpan)) return "Int64";
        return "String";
    }

    private static string MapCassandraType(Type clrType)
    {
        Type t = UnwrapType(clrType);
        if (t == typeof(Guid)) return "uuid";
        if (t == typeof(bool)) return "boolean";
        if (t == typeof(sbyte)) return "tinyint";
        if (t == typeof(byte) || t == typeof(short)) return "smallint";
        if (t == typeof(ushort) || t == typeof(int)) return "int";
        if (t == typeof(uint) || t == typeof(long)) return "bigint";
        if (t == typeof(ulong) || t == typeof(BigInteger)) return "varint";
        if (t == typeof(float)) return "float";
        if (t == typeof(double)) return "double";
        if (t == typeof(decimal)) return "decimal";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "timestamp";
        if (t == typeof(DateOnly)) return "date";
        if (t == typeof(TimeOnly)) return "time";
        if (t == typeof(TimeSpan)) return "duration";
        if (t == typeof(byte[])) return "blob";
        return "text";
    }

    private static string ResolveClickHouseParameterType(object? value)
    {
        if (value == null)
            return "Nullable(String)";
        return MapClickHouseType(value.GetType());
    }

    #endregion

    #region Helpers

    private sealed record ColumnBinding(string SourceName, string TargetName);

    private sealed class ResolvedColumnSpec(
        List<ColumnBinding> columns,
        List<string> primaryKeys,
        HashSet<string> primaryKeySet)
    {
        public List<ColumnBinding> Columns { get; } = columns;
        public List<string> PrimaryKeys { get; } = primaryKeys;
        public HashSet<string> PrimaryKeySet { get; } = primaryKeySet;
    }

    private static ResolvedColumnSpec ResolveColumnSpec(
        IReadOnlyList<INpOnRowWrapper> rows,
        DataTransferOptions options)
    {
        var mappings = options.ColumnMappings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seenSourceCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bindings = new List<ColumnBinding>();

        foreach (var row in rows)
        {
            var cells = row.GetRowWrapper();
            foreach (var sourceName in cells.Keys)
            {
                if (!seenSourceCols.Add(sourceName))
                    continue;

                string targetName = mappings.TryGetValue(sourceName, out string? mapped) && !string.IsNullOrWhiteSpace(mapped)
                    ? mapped
                    : sourceName;

                string safeTarget = SqlIdentifierValidator.EnsureValidIdentifier(targetName, nameof(targetName));
                bindings.Add(new ColumnBinding(sourceName, safeTarget));
            }
        }

        var targetNameSet = new HashSet<string>(bindings.Select(b => b.TargetName), StringComparer.OrdinalIgnoreCase);
        var primaryKeys = new List<string>();
        var pkSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (options.PrimaryKeyColumns != null)
        {
            foreach (string rawPk in options.PrimaryKeyColumns)
            {
                string safePk = SqlIdentifierValidator.EnsureValidIdentifier(rawPk, nameof(options.PrimaryKeyColumns));
                string resolvedPk = mappings.TryGetValue(safePk, out string? mappedPk) && !string.IsNullOrWhiteSpace(mappedPk)
                    ? SqlIdentifierValidator.EnsureValidIdentifier(mappedPk, nameof(options.ColumnMappings))
                    : safePk;

                if (targetNameSet.Contains(resolvedPk) && pkSet.Add(resolvedPk))
                    primaryKeys.Add(resolvedPk);
                else if (targetNameSet.Contains(safePk) && pkSet.Add(safePk))
                    primaryKeys.Add(safePk);
            }
        }

        return new ResolvedColumnSpec(bindings, primaryKeys, pkSet);
    }

    private static List<List<INpOnRowWrapper>> ChunkRows(
        IReadOnlyList<INpOnRowWrapper> rows,
        int maxRowsPerChunk,
        ResolvedColumnSpec? deduplicateSpec)
    {
        var chunks = new List<List<INpOnRowWrapper>>();
        var current = new List<INpOnRowWrapper>(Math.Min(rows.Count, maxRowsPerChunk));
        HashSet<string>? seenKeysInChunk = deduplicateSpec != null
            ? new HashSet<string>(StringComparer.Ordinal)
            : null;

        foreach (var row in rows)
        {
            string? pkFingerprint = deduplicateSpec != null
                ? BuildRowPkFingerprint(row, deduplicateSpec)
                : null;

            bool needsSplit = current.Count >= maxRowsPerChunk
                              || (pkFingerprint != null && seenKeysInChunk != null && !seenKeysInChunk.Add(pkFingerprint));

            if (needsSplit && current.Count > EmptyCount)
            {
                chunks.Add(current);
                current = new List<INpOnRowWrapper>(Math.Min(rows.Count, maxRowsPerChunk));
                if (seenKeysInChunk != null)
                {
                    seenKeysInChunk.Clear();
                    if (pkFingerprint != null)
                        seenKeysInChunk.Add(pkFingerprint);
                }
            }

            current.Add(row);
        }

        if (current.Count > EmptyCount)
            chunks.Add(current);

        return chunks;
    }

    private static string? BuildRowPkFingerprint(INpOnRowWrapper row, ResolvedColumnSpec spec)
    {
        if (spec.PrimaryKeys.Count == EmptyCount)
            return null;

        var cells = row.GetRowWrapper();
        var parts = new string[spec.PrimaryKeys.Count];
        for (int i = FirstIndex; i < spec.PrimaryKeys.Count; i++)
        {
            string targetPk = spec.PrimaryKeys[i];
            var binding = spec.Columns.FirstOrDefault(b => string.Equals(b.TargetName, targetPk, StringComparison.OrdinalIgnoreCase));
            object? val = binding != null ? TryReadCellValue(cells, binding.SourceName) : null;
            parts[i] = Convert.ToString(val, CultureInfo.InvariantCulture) ?? "<NULL>";
        }

        return string.Join(DefaultColumnKeySeparator, parts);
    }

    private static List<Dictionary<string, object?>> BuildDocumentList(
        EDb targetDb,
        IReadOnlyList<INpOnRowWrapper> rows,
        ResolvedColumnSpec spec,
        bool flattenNestedObjects)
    {
        var docs = new List<Dictionary<string, object?>>(rows.Count);
        foreach (var row in rows)
        {
            var cells = row.GetRowWrapper();
            var doc = new Dictionary<string, object?>(spec.Columns.Count, StringComparer.Ordinal);
            foreach (var col in spec.Columns)
            {
                object? rawVal = TryReadCellValue(cells, col.SourceName);
                doc[col.TargetName] = NormalizeValueForTarget(targetDb, rawVal, flattenNestedObjects);
            }
            docs.Add(doc);
        }
        return docs;
    }

    private static string? BuildCompositeKeyValue(
        IReadOnlyDictionary<string, object?> doc,
        IReadOnlyList<string> primaryKeys)
    {
        var parts = new List<string>(primaryKeys.Count);
        foreach (string pk in primaryKeys)
        {
            if (doc.TryGetValue(pk, out object? val) && val != null)
                parts.Add(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty);
        }

        return parts.Count > EmptyCount ? string.Join("_", parts) : null;
    }

    private static object? TryReadCellValue(IReadOnlyDictionary<string, INpOnCell> cells, string columnName)
    {
        if (cells.TryGetValue(columnName, out var exact))
            return exact?.ValueAsObject;

        foreach (var kvp in cells)
        {
            if (string.Equals(kvp.Key, columnName, StringComparison.OrdinalIgnoreCase))
                return kvp.Value?.ValueAsObject;
        }

        return null;
    }

    private static DateTime NormalizeUtcDateTime(DateTime dt) =>
        dt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : dt.ToUniversalTime();

    private static bool IsScalarOrBinary(object value) =>
        value is string
            or byte[]
            or bool
            or sbyte or byte
            or short or ushort
            or int or uint
            or long or ulong
            or float or double or decimal
            or Guid
            or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan
            or BigInteger;

    private static string QuoteDouble(string safeIdentifier) => $"\"{safeIdentifier}\"";
    private static string QuoteBracket(string safeIdentifier) => $"[{safeIdentifier}]";
    private static string QuoteBacktick(string safeIdentifier) => $"`{safeIdentifier}`";

    #endregion
}
