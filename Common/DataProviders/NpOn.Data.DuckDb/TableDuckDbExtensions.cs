using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.DuckDbExtCm.Results;

namespace Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;

public static class TableDuckDbExtensions
{
    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsInsert(
        this INpOnTableWrapper table, string tableName)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        if (table.NameToIndexMap is not { Count: > 0 } nameMap || table.RawData is not { Count: > 0 } rawData)
            throw new ArgumentException("Table must provide NameToIndexMap and RawData for DuckDB insert.");

        var columns = nameMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var colIndices = columns.Select(c => nameMap[c]).ToArray();
        var parameters = new List<INpOnDbCommandParam>(rawData.Count * columns.Count);
        var sql = new StringBuilder(rawData.Count * columns.Count * 12);

        sql.Append("INSERT INTO ").Append(cleanTable)
           .Append(" (").Append(string.Join(", ", columns.Select(c => $"\"{c}\""))).Append(") VALUES ");

        int pIdx = 0;
        for (int r = 0; r < rawData.Count; r++)
        {
            if (r > 0) sql.Append(", ");
            sql.Append('(');
            for (int c = 0; c < colIndices.Length; c++)
            {
                if (c > 0) sql.Append(", ");
                string pName = $"p_{pIdx++}";
                sql.Append('$').Append(pName);
                parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(rawData[r][colIndices[c]])));
            }
            sql.Append(')');
        }
        sql.Append(';');
        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsMerge(
        this INpOnTableWrapper table, string tableName)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        if (table.NameToIndexMap is not { Count: > 0 } nameMap || table.RawData is not { Count: > 0 } rawData)
            throw new ArgumentException("Table must provide NameToIndexMap and RawData for DuckDB merge.");

        var (insertSql, parameters) = ToDuckDbParamsInsert(table, cleanTable);
        var columns = nameMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var pkCols = table.PrimaryKeyColumns is { Count: > 0 } ? table.PrimaryKeyColumns : [columns[0]];
        var pkSet = new HashSet<string>(pkCols, StringComparer.OrdinalIgnoreCase);
        var updateCols = columns.Where(c => !pkSet.Contains(c)).ToList();

        string baseSql = insertSql.TrimEnd(';');
        string conflictTarget = string.Join(", ", pkCols.Select(c => $"\"{c}\""));
        string suffix = updateCols.Count > 0
            ? $" ON CONFLICT ({conflictTarget}) DO UPDATE SET {string.Join(", ", updateCols.Select(c => $"\"{c}\" = EXCLUDED.\"{c}\""))};"
            : $" ON CONFLICT ({conflictTarget}) DO NOTHING;";

        return (baseSql + suffix, parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsUpdate(
        this INpOnTableWrapper table, string tableName) => ToDuckDbParamsMerge(table, tableName);

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToDuckDbParamsDelete(
        this INpOnTableWrapper table, string tableName)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(tableName));

        if (table.NameToIndexMap is not { Count: > 0 } nameMap || table.RawData is not { Count: > 0 } rawData)
            throw new ArgumentException("Table must provide NameToIndexMap and RawData for DuckDB delete.");

        var columns = nameMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var pkCols = table.PrimaryKeyColumns is { Count: > 0 } ? table.PrimaryKeyColumns : [columns[0]];
        var parameters = new List<INpOnDbCommandParam>(rawData.Count * pkCols.Count);
        var sql = new StringBuilder(rawData.Count * 64);

        int pIdx = 0;
        for (int r = 0; r < rawData.Count; r++)
        {
            var whereParts = new List<string>(pkCols.Count);
            foreach (string pk in pkCols)
            {
                int colIdx = nameMap[pk];
                string pName = $"p_{pIdx++}";
                whereParts.Add($"\"{pk}\" = ${pName}");
                parameters.Add(new NpOnDbCommandParam(pName, DuckDbUtils.ConvertToDuckDbParameterValue(rawData[r][colIdx])));
            }
            sql.Append("DELETE FROM ").Append(cleanTable).Append(" WHERE ").Append(string.Join(" AND ", whereParts)).Append(';');
        }

        return (sql.ToString(), parameters);
    }
}
