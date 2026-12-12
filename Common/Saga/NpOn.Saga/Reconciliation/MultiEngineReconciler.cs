using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.Saga.Reconciliation;

public sealed record EngineSnapshotConfig(
    EDb Engine,
    IBulkCapableFactoryWrapper Repository,
    string TableName,
    string PrimaryKeyColumn = "id",
    string VersionColumn = "version_id",
    string? IsDeletedColumn = "is_deleted",
    bool EnforceClickHouseFinal = true,
    string? WhereClause = null,
    ISagaSnapshotDialectProvider? DialectProvider = null);

public sealed record EngineSnapshotStats(
    EDb Engine,
    string TableName,
    long RowCount,
    long VersionSum,
    ulong Checksum,
    bool UsedClickHouseFinal,
    IReadOnlyList<(string Key, long Version)> Rows);

public sealed record EngineDivergenceDetail(
    EDb Engine,
    string TableName,
    long ExpectedRowCount,
    long ActualRowCount,
    long ExpectedVersionSum,
    long ActualVersionSum,
    ulong ExpectedChecksum,
    ulong ActualChecksum,
    string Reason);

public sealed record ReconciliationReport(
    bool IsConsistent,
    EErrorCode ErrorCode,
    EngineSnapshotStats SourceOfTruth,
    IReadOnlyList<EngineSnapshotStats> Targets,
    IReadOnlyList<EngineDivergenceDetail> Divergences);

/// <summary>
/// Cross-engine read-side snapshot reconciler verifying <c>RowCount</c>, <c>VersionSum</c>, and order-independent
/// 64-bit FNV-1a/XOR <c>Checksum</c> across PostgreSQL SoT, YugaByteDB, ClickHouse (enforcing <c>FINAL</c> + <c>is_deleted = 0</c>),
/// ScyllaDB/Cassandra, MongoDB, MySQL, DuckDB, and SQLite.
/// </summary>
public static class MultiEngineReconciler
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    public static async Task<ReconciliationReport> ReconcileAsync(
        EngineSnapshotConfig sourceOfTruth,
        IReadOnlyList<EngineSnapshotConfig> targets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceOfTruth);
        ArgumentNullException.ThrowIfNull(targets);

        var sotStats = await CaptureSnapshotAsync(sourceOfTruth, cancellationToken).ConfigureAwait(false);
        var targetStats = new List<EngineSnapshotStats>(targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            targetStats.Add(await CaptureSnapshotAsync(targets[i], cancellationToken).ConfigureAwait(false));
        }

        return CompareSnapshots(sotStats, targetStats);
    }

    public static ReconciliationReport CompareSnapshots(
        EngineSnapshotStats sourceOfTruth,
        IReadOnlyList<EngineSnapshotStats> targets)
    {
        ArgumentNullException.ThrowIfNull(sourceOfTruth);
        ArgumentNullException.ThrowIfNull(targets);

        var divergences = new List<EngineDivergenceDetail>();
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (t.RowCount != sourceOfTruth.RowCount ||
                t.VersionSum != sourceOfTruth.VersionSum ||
                t.Checksum != sourceOfTruth.Checksum)
            {
                divergences.Add(new EngineDivergenceDetail(
                    t.Engine,
                    t.TableName,
                    sourceOfTruth.RowCount,
                    t.RowCount,
                    sourceOfTruth.VersionSum,
                    t.VersionSum,
                    sourceOfTruth.Checksum,
                    t.Checksum,
                    $"Snapshot mismatch on {t.Engine}.{t.TableName} (FINAL={t.UsedClickHouseFinal}): " +
                    $"Expected Rows={sourceOfTruth.RowCount}, VerSum={sourceOfTruth.VersionSum}, Checksum=0x{sourceOfTruth.Checksum:X16}; " +
                    $"Observed Rows={t.RowCount}, VerSum={t.VersionSum}, Checksum=0x{t.Checksum:X16}."));
            }
        }

        bool isConsistent = divergences.Count == 0;
        return new ReconciliationReport(
            isConsistent,
            isConsistent ? EErrorCode.NoErrorCode : EErrorCode.ReconciliationDivergence,
            sourceOfTruth,
            targets,
            divergences);
    }

    public static async Task<EngineSnapshotStats> CaptureSnapshotAsync(
        EngineSnapshotConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(config.Repository);
        cancellationToken.ThrowIfCancellationRequested();

        SqlIdentifierValidator.EnsureValidIdentifier(config.PrimaryKeyColumn, nameof(config.PrimaryKeyColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(config.VersionColumn, nameof(config.VersionColumn));
        if (!string.IsNullOrWhiteSpace(config.IsDeletedColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(config.IsDeletedColumn, nameof(config.IsDeletedColumn));

        var rows = new List<(string Key, long Version)>();
        bool canUseAdapterFastSnapshot = !(config.Engine == EDb.ClickHouse && !config.EnforceClickHouseFinal);
        if (canUseAdapterFastSnapshot && config.Repository is ISagaDbAdapter sagaAdapter)
        {
            var adapterPairs = await sagaAdapter.ReadSnapshotPairsAsync(
                config.TableName,
                config.PrimaryKeyColumn,
                config.VersionColumn,
                config.WhereClause,
                cancellationToken).ConfigureAwait(false);
            if (adapterPairs != null)
            {
                rows.AddRange(adapterPairs);
                long sum = 0;
                for (int i = 0; i < rows.Count; i++)
                    sum += rows[i].Version;

                return new EngineSnapshotStats(
                    config.Engine,
                    config.TableName,
                    rows.Count,
                    sum,
                    ComputeChecksum(rows),
                    config.Engine == EDb.ClickHouse && config.EnforceClickHouseFinal,
                    rows);
            }
        }

        IBaseNpOnDbCommand command = BuildSnapshotCommand(config);
        using var result = await config.Repository.ExecuteAsync(command).ConfigureAwait(false);
        if (result == null || !result.Status)
        {
            throw result?.LastException ?? new InvalidOperationException(
                $"Snapshot query failed on {config.Engine}.{config.TableName}: {result?.ErrorMessage ?? "unknown error"}");
        }

        if (result is INpOnTableWrapper table)
        {
            if (table.RawData is { Count: > 0 } rawRows)
            {
                int pkIdx = 0;
                int verIdx = 1;
                if (table.NameToIndexMap != null)
                {
                    if (table.NameToIndexMap.TryGetValue(config.PrimaryKeyColumn, out int mappedPk))
                        pkIdx = mappedPk;
                    else if (config.Engine == EDb.MongoDb && table.NameToIndexMap.TryGetValue("_id", out int mongoPk))
                        pkIdx = mongoPk;

                    if (table.NameToIndexMap.TryGetValue(config.VersionColumn, out int mappedVer))
                        verIdx = mappedVer;
                }

                for (int r = 0; r < rawRows.Count; r++)
                {
                    var row = rawRows[r];
                    if (row.Length <= Math.Max(pkIdx, verIdx))
                        continue;

                    object? rawPk = SagaAdapterHelpers.NormalizeDbCell(row[pkIdx]);
                    object? rawVer = SagaAdapterHelpers.NormalizeDbCell(row[verIdx]);
                    if (rawPk == null || rawVer == null)
                        continue;

                    string keyStr = rawPk is Guid g ? g.ToString("D") : rawPk.ToString() ?? string.Empty;
                    long ver = Convert.ToInt64(rawVer, CultureInfo.InvariantCulture);
                    rows.Add((keyStr, ver));
                }
            }
            else if (table.RowWrappers is { Count: > 0 } rowWrappers)
            {
                foreach (var rowWrapper in rowWrappers.Values)
                {
                    if (rowWrapper == null)
                        continue;

                    var cells = rowWrapper.GetRowWrapper();
                    if (!TryGetCell(cells, config.PrimaryKeyColumn, out var pkCell) &&
                        !(config.Engine == EDb.MongoDb && TryGetCell(cells, "_id", out pkCell)))
                    {
                        continue;
                    }

                    if (!TryGetCell(cells, config.VersionColumn, out var verCell))
                        continue;

                    object? rawPk = SagaAdapterHelpers.NormalizeDbCell(pkCell?.ValueAsObject);
                    object? rawVer = SagaAdapterHelpers.NormalizeDbCell(verCell?.ValueAsObject);
                    if (rawPk == null || rawVer == null)
                        continue;

                    string keyStr = rawPk is Guid g ? g.ToString("D") : rawPk.ToString() ?? string.Empty;
                    long ver = Convert.ToInt64(rawVer, CultureInfo.InvariantCulture);
                    rows.Add((keyStr, ver));
                }
            }
        }

        long versionSum = 0;
        for (int i = 0; i < rows.Count; i++)
            versionSum += rows[i].Version;

        ulong checksum = ComputeChecksum(rows);
        return new EngineSnapshotStats(
            config.Engine,
            config.TableName,
            rows.Count,
            versionSum,
            checksum,
            config.Engine == EDb.ClickHouse && config.EnforceClickHouseFinal,
            rows);
    }

    public static ulong ComputeChecksum(IEnumerable<(string Key, long Version)> rows)
    {
        ulong checksum = 0;
        foreach (var (key, version) in rows)
        {
            ulong keyHash = Fnv1a64(key);
            ulong verMix = SplitMix64(unchecked((ulong)version));
            checksum ^= keyHash ^ verMix;
        }
        return checksum;
    }

    private static IBaseNpOnDbCommand BuildSnapshotCommand(EngineSnapshotConfig config)
    {
        if (config.DialectProvider != null && config.DialectProvider.Engine == config.Engine)
        {
            return config.DialectProvider.BuildSnapshotCommand(config);
        }

        if (config.Engine == EDb.ClickHouse)
        {
            string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(config.TableName);
            SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(config.TableName));

            string sql = config.EnforceClickHouseFinal
                ? BuildFallbackClickHouseFinalQuery(
                    cleanTable,
                    config.PrimaryKeyColumn,
                    config.VersionColumn,
                    config.IsDeletedColumn,
                    config.WhereClause)
                : BuildRawClickHouseQuery(cleanTable, config.PrimaryKeyColumn, config.VersionColumn, config.WhereClause);

            return new NpOnDbCommand(EDb.ClickHouse, sql);
        }

        if (config.Engine == EDb.MongoDb)
        {
            string coll = SagaAdapterHelpers.StripDefaultPostgresSchema(config.TableName);
            SqlIdentifierValidator.EnsureValidQualifiedIdentifier(coll, nameof(config.TableName));
            return new NpOnDbCommand(EDb.MongoDb, string.IsNullOrWhiteSpace(config.WhereClause) ? "{}" : config.WhereClause);
        }

        if (config.Engine is EDb.Cassandra or EDb.ScyllaDb)
        {
            string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(config.TableName);
            SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(config.TableName));
            string cql = $"SELECT {config.PrimaryKeyColumn}, {config.VersionColumn} FROM {cleanTable}";
            if (!string.IsNullOrWhiteSpace(config.WhereClause))
                cql += $" WHERE {config.WhereClause}";
            return new NpOnDbCommand(config.Engine, cql);
        }

        string cleanSqlTable = config.Engine is EDb.Postgres or EDb.YugaBytePg
            ? config.TableName
            : SagaAdapterHelpers.StripDefaultPostgresSchema(config.TableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanSqlTable, nameof(config.TableName));

        string quotedPk = config.Engine switch
        {
            EDb.MySql => $"`{config.PrimaryKeyColumn}`",
            EDb.Mssql => $"[{config.PrimaryKeyColumn}]",
            _ => $"\"{config.PrimaryKeyColumn}\""
        };
        string quotedVer = config.Engine switch
        {
            EDb.MySql => $"`{config.VersionColumn}`",
            EDb.Mssql => $"[{config.VersionColumn}]",
            _ => $"\"{config.VersionColumn}\""
        };

        string query = $"SELECT {quotedPk}, {quotedVer} FROM {cleanSqlTable}";
        if (!string.IsNullOrWhiteSpace(config.WhereClause))
            query += $" WHERE {config.WhereClause}";
        query += ";";

        return new NpOnDbCommand(config.Engine, query);
    }

    private static string BuildFallbackClickHouseFinalQuery(
        string cleanTable,
        string pkColumn,
        string versionColumn,
        string? isDeletedColumn,
        string? whereClause)
    {
        var sb = new StringBuilder(256);
        sb.Append("SELECT ").Append(pkColumn).Append(", ").Append(versionColumn)
            .Append(" FROM ").Append(cleanTable).Append(" FINAL");

        var predicates = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(isDeletedColumn))
            predicates.Add($"{isDeletedColumn} = 0");
        if (!string.IsNullOrWhiteSpace(whereClause))
            predicates.Add($"({whereClause})");

        if (predicates.Count > 0)
            sb.Append(" WHERE ").Append(string.Join(" AND ", predicates));

        return sb.ToString();
    }

    private static string BuildRawClickHouseQuery(
        string cleanTable,
        string pkColumn,
        string versionColumn,
        string? whereClause)
    {
        string sql = $"SELECT {pkColumn}, {versionColumn} FROM {cleanTable}";
        if (!string.IsNullOrWhiteSpace(whereClause))
            sql += $" WHERE {whereClause}";
        return sql;
    }

    private static ulong Fnv1a64(string text)
    {
        ulong hash = FnvOffsetBasis;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            hash ^= (byte)(ch & 0xFF);
            hash *= FnvPrime;
            if (ch > 0xFF)
            {
                hash ^= (byte)(ch >> 8);
                hash *= FnvPrime;
            }
        }
        return hash;
    }

    private static bool TryGetCell(
        IReadOnlyDictionary<string, INpOnCell> cells,
        string columnName,
        out INpOnCell? cell)
    {
        if (cells.TryGetValue(columnName, out cell))
            return true;

        foreach (var kv in cells)
        {
            if (string.Equals(kv.Key, columnName, StringComparison.OrdinalIgnoreCase))
            {
                cell = kv.Value;
                return true;
            }
        }

        cell = null;
        return false;
    }

    private static ulong SplitMix64(ulong z)
    {
        z += 0x9e3779b97f4a7c15UL;
        z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
        z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
        return z ^ (z >> 31);
    }
}
