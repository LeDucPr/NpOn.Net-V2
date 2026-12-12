using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.NpOn.DuckDbExtCm.Results;

namespace Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;

/// <summary>
/// Dynamic IL Emit SQL parameter builders for DuckDB using cached <see cref="BulkDomainRowExtractor"/> delegates
/// (zero reflection on hot paths).
/// </summary>
public static class BaseDomainDuckDbExtensions
{
    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsInsert(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Empty domain list.", nameof(domains));

        var (tableName, columnNames, rows) = BulkDomainRowExtractor.Extract(
            domains,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        var quotedCols = string.Join(", ", columnNames.Select(c => $"\"{c}\""));
        var parameters = new List<INpOnDbCommandParam>(rows.Length * columnNames.Length);
        var sql = new StringBuilder(rows.Length * columnNames.Length * 12);

        sql.Append("INSERT INTO ").Append(cleanTable).Append(" (").Append(quotedCols).Append(") VALUES ");
        int pIdx = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            if (r > 0) sql.Append(", ");
            sql.Append('(');
            for (int c = 0; c < columnNames.Length; c++)
            {
                if (c > 0) sql.Append(", ");
                string pName = $"p_{pIdx++}";
                sql.Append('$').Append(pName);
                parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(rows[r][c])));
            }
            sql.Append(')');
        }
        sql.Append(';');
        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Empty domain list.", nameof(domains));

        var (tableName, columnNames, pkColumns, rows) = BulkDomainRowExtractor.ExtractWithKeys(
            domains,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        if (pkColumns.Length == 0)
            throw new InvalidOperationException($"Type '{domains[0].GetType().Name}' has no primary key.");

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        var pkSet = new HashSet<string>(pkColumns, StringComparer.OrdinalIgnoreCase);
        var parameters = new List<INpOnDbCommandParam>(rows.Length * columnNames.Length);
        var sql = new StringBuilder(rows.Length * 128);
        int pIdx = 0;

        for (int r = 0; r < rows.Length; r++)
        {
            var setClauses = new List<string>(columnNames.Length);
            var whereClauses = new List<string>(pkColumns.Length);

            for (int c = 0; c < columnNames.Length; c++)
            {
                string col = columnNames[c];
                object? val = rows[r][c];
                if (pkSet.Contains(col))
                {
                    if (val == null)
                        throw new InvalidOperationException($"Primary key '{col}' cannot be null.");
                    string pName = $"p_{pIdx++}";
                    whereClauses.Add($"\"{col}\" = ${pName}");
                    parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(val)));
                }
                else
                {
                    if (!isUseDefaultWhenNull && val == null)
                        continue;
                    string pName = $"p_{pIdx++}";
                    setClauses.Add($"\"{col}\" = ${pName}");
                    parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(val)));
                }
            }

            if (setClauses.Count == 0)
                continue;

            sql.Append("UPDATE ").Append(cleanTable)
               .Append(" SET ").Append(string.Join(", ", setClauses))
               .Append(" WHERE ").Append(string.Join(" AND ", whereClauses)).Append(';');
        }

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Empty domain list.", nameof(domains));

        var (tableName, columnNames, pkColumns, rows) = BulkDomainRowExtractor.ExtractWithKeys(
            domains,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        if (pkColumns.Length == 0)
            throw new InvalidOperationException($"Type '{domains[0].GetType().Name}' has no primary key.");

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        var pkSet = new HashSet<string>(pkColumns, StringComparer.OrdinalIgnoreCase);
        var updateCols = columnNames.Where(c => !pkSet.Contains(c)).ToArray();

        string quotedCols = string.Join(", ", columnNames.Select(c => $"\"{c}\""));
        string quotedPks = string.Join(", ", pkColumns.Select(c => $"\"{c}\""));

        var parameters = new List<INpOnDbCommandParam>(rows.Length * columnNames.Length);
        var sql = new StringBuilder(rows.Length * columnNames.Length * 12);
        sql.Append("INSERT INTO ").Append(cleanTable).Append(" (").Append(quotedCols).Append(") VALUES ");

        int pIdx = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            if (r > 0) sql.Append(", ");
            sql.Append('(');
            for (int c = 0; c < columnNames.Length; c++)
            {
                if (c > 0) sql.Append(", ");
                string pName = $"p_{pIdx++}";
                sql.Append('$').Append(pName);
                parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(rows[r][c])));
            }
            sql.Append(')');
        }

        if (updateCols.Length > 0)
        {
            sql.Append(" ON CONFLICT (").Append(quotedPks).Append(") DO UPDATE SET ")
               .Append(string.Join(", ", updateCols.Select(c => $"\"{c}\" = EXCLUDED.\"{c}\"")));
        }
        else
        {
            sql.Append(" ON CONFLICT (").Append(quotedPks).Append(") DO NOTHING");
        }
        sql.Append(';');

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsDelete(
        this List<BaseDomain> domains)
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Empty domain list.", nameof(domains));

        var (tableName, columnNames, pkColumns, rows) = BulkDomainRowExtractor.ExtractWithKeys(
            domains,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        if (pkColumns.Length == 0)
            throw new InvalidOperationException($"Type '{domains[0].GetType().Name}' has no primary key.");

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        var pkIndices = new int[pkColumns.Length];
        for (int i = 0; i < pkColumns.Length; i++)
        {
            pkIndices[i] = Array.FindIndex(columnNames, c => string.Equals(c, pkColumns[i], StringComparison.OrdinalIgnoreCase));
        }

        var parameters = new List<INpOnDbCommandParam>(rows.Length * pkColumns.Length);
        var sql = new StringBuilder(rows.Length * 64);
        int pIdx = 0;

        for (int r = 0; r < rows.Length; r++)
        {
            var whereParts = new List<string>(pkColumns.Length);
            for (int k = 0; k < pkColumns.Length; k++)
            {
                object? pkVal = rows[r][pkIndices[k]];
                if (pkVal == null)
                    throw new InvalidOperationException($"Primary key '{pkColumns[k]}' cannot be null.");
                string pName = $"p_{pIdx++}";
                whereParts.Add($"\"{pkColumns[k]}\" = ${pName}");
                parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(pkVal)));
            }

            sql.Append("DELETE FROM ").Append(cleanTable).Append(" WHERE ").Append(string.Join(" AND ", whereParts)).Append(';');
        }

        return (sql.ToString(), parameters);
    }
}
