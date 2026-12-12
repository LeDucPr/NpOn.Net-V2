using System.Data;
using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Infrastructures.NpOn.MssqlExtCm.Results;
using Microsoft.Data.SqlClient;

namespace Common.Infrastructures.DbFactories.NpOn.MssqlFactory;

public static class BaseDomainMssqlExtensions
{
    public static (string CommandText, List<SqlParameter> Parameters) ToMssqlParamsInsert
        (this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        if (meta.Fields.Count == 0)
            throw new Exception($"Type {type.Name} has no [Field] mapped members");

        var parameters = new List<SqlParameter>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 20);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var cols = new List<string>(meta.Fields.Count);
            var paramNames = new List<string>(meta.Fields.Count);

            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                {
                    continue;
                }

                var (paramValue, sqlDbType) = MssqlUtils.NormalizeForMssql(raw);
                string param = $"@p_{i}_{cols.Count}";
                cols.Add($"[{field.ColumnName}]");
                paramNames.Add(param);

                var p = new SqlParameter(param, paramValue ?? DBNull.Value);
                if (sqlDbType != SqlDbType.Variant) p.SqlDbType = sqlDbType;
                parameters.Add(p);
            }

            if (cols.Count == 0) continue;

            sql.Append($"INSERT INTO [{meta.TableName}] ({string.Join(",", cols)}) VALUES ({string.Join(",", paramNames)});");
        }

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<SqlParameter> Parameters) ToMssqlParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        var parameters = new List<SqlParameter>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 20);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var setClauses = new List<string>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.NonPrimaryKeyFields.Count; f++)
            {
                var field = meta.NonPrimaryKeyFields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType))) continue;

                var (val, sqlType) = MssqlUtils.NormalizeForMssql(raw);
                string param = $"@v_{i}_{field.ColumnName.Replace(" ", "_")}";
                var p = new SqlParameter(param, val ?? DBNull.Value);
                if (sqlType != SqlDbType.Variant) p.SqlDbType = sqlType;
                parameters.Add(p);

                setClauses.Add($"[{field.ColumnName}] = {param}");
            }

            if (setClauses.Count == 0) continue;

            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParam = $"@pk_{i}_{j}";
                var pkVal = pkMember.FastGetter(domain);
                if (pkVal == null) throw new Exception($"Primary key for {pkMember.ColumnName} cannot be null");

                var (pkValue, pkType) = MssqlUtils.NormalizeForMssql(pkVal);
                var p = new SqlParameter(pkParam, pkValue);
                if (pkType != SqlDbType.Variant) p.SqlDbType = pkType;
                parameters.Add(p);
                pkConditions.Add($"[{pkMember.ColumnName}] = {pkParam}");
            }

            sql.Append($"UPDATE [{meta.TableName}] SET {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", pkConditions)};");
        }

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<SqlParameter> Parameters) ToMssqlParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0) throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        var parameters = new List<SqlParameter>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 24);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var allCols = new List<string>(meta.Fields.Count);
            var allParams = new List<string>(meta.Fields.Count);
            var updateSets = new List<string>(meta.NonPrimaryKeyFields.Count);
            var matchConditions = new List<string>(meta.PrimaryKeys.Count);

            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType))) continue;

                var (val, sqlType) = MssqlUtils.NormalizeForMssql(raw);
                string param = $"@m_{i}_{field.ColumnName.Replace(" ", "_")}";
                var p = new SqlParameter(param, val ?? DBNull.Value);
                if (sqlType != SqlDbType.Variant) p.SqlDbType = sqlType;
                parameters.Add(p);

                allCols.Add($"[{field.ColumnName}]");
                allParams.Add(param);

                if (field.IsPrimaryKey)
                    matchConditions.Add($"target.[{field.ColumnName}] = {param}");
                else
                    updateSets.Add($"target.[{field.ColumnName}] = {param}");
            }

            if (matchConditions.Count == 0) continue;

            sql.AppendLine($"MERGE INTO [{meta.TableName}] AS target");
            sql.AppendLine($"USING (SELECT 1 as dual) AS source ON ({string.Join(" AND ", matchConditions)})");
            if (updateSets.Count > 0)
            {
                sql.AppendLine($"WHEN MATCHED THEN UPDATE SET {string.Join(", ", updateSets)}");
            }
            sql.AppendLine($"WHEN NOT MATCHED THEN INSERT ({string.Join(",", allCols)}) VALUES ({string.Join(",", allParams)});");
        }

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<SqlParameter> Parameters) ToMssqlParamsDelete(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0) throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        var parameters = new List<SqlParameter>(domains.Count * meta.PrimaryKeys.Count);
        var sql = new StringBuilder(domains.Count * 32);
        sql.Append($"DELETE FROM [{meta.TableName}] WHERE ");

        var orClauses = new List<string>(domains.Count);
        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParam = $"@d_{i}_{j}";
                var raw = pkMember.FastGetter(domain);
                if (raw == null) continue;

                var (val, sqlType) = MssqlUtils.NormalizeForMssql(raw);
                var p = new SqlParameter(pkParam, val);
                if (sqlType != SqlDbType.Variant) p.SqlDbType = sqlType;
                parameters.Add(p);
                pkConditions.Add($"[{pkMember.ColumnName}] = {pkParam}");
            }
            if (pkConditions.Count > 0) orClauses.Add($"({string.Join(" AND ", pkConditions)})");
        }

        sql.Append(string.Join(" OR ", orClauses));
        return (sql.ToString(), parameters);
    }

    private static bool IsDefaultValue(object value, Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type) ?? type;
        if (!underlyingType.IsValueType) return false;
        if (underlyingType == typeof(Guid) && value is Guid g) return g == Guid.Empty;
        if (underlyingType == typeof(DateTime) && value is DateTime d) return d == DateTime.MinValue;
        return false;
    }
}
