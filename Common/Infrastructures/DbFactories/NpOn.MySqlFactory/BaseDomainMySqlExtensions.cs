using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Infrastructures.NpOn.MySqlExtCm.Results;
using MySqlConnector;

namespace Common.Infrastructures.DbFactories.NpOn.MySqlFactory;

public static class BaseDomainExtensions
{
    public static (string CommandText, List<MySqlParameter> Parameters) ToMySqlParamsInsert
        (this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        for (int i = 1; i < domains.Count; i++)
        {
            if (domains[i].GetType() != type)
                throw new Exception("All domains must be of the same type");
        }

        if (meta.Fields.Count == 0)
            throw new Exception($"Type {type.Name} has no [Field] mapped members");

        var parameters = new List<MySqlParameter>(domains.Count * meta.Fields.Count);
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

                var (paramValue, npgType) = NormalizeForMySqlConnector(raw);
                string param = $"@p_{i}_{cols.Count}";
                cols.Add(field.ColumnName);
                paramNames.Add(param);

                var p = new MySqlParameter(param, paramValue ?? DBNull.Value);
                if (npgType.HasValue) p.MySqlDbType = npgType.Value;
                parameters.Add(p);
            }

            if (cols.Count == 0) continue;

            sql.Append(
                $"INSERT INTO {meta.TableName} ({string.Join(",", cols)}) VALUES ({string.Join(",", paramNames)});");
        }

        return (sql.ToString(), parameters);
    }


    public static (string CommandText, List<MySqlParameter> Parameters) ToMySqlParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        var parameters = new List<MySqlParameter>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 20);
        var tableName = meta.TableName;

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var setClauses = new List<string>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.NonPrimaryKeyFields.Count; f++)
            {
                var field = meta.NonPrimaryKeyFields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                {
                    continue;
                }

                var (val, npgType) = NormalizeForMySqlConnector(raw);
                string param = $"@v_{i}_{field.ColumnName}";
                var p = new MySqlParameter(param, val ?? DBNull.Value);
                if (npgType.HasValue) p.MySqlDbType = npgType.Value;
                parameters.Add(p);

                setClauses.Add($"{field.ColumnName} = {param}");
            }

            if (setClauses.Count == 0) continue;

            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParam = $"@pk_{i}_{j}";
                var pkVal = pkMember.FastGetter(domain);
                if (pkVal == null)
                    throw new Exception(
                        $"Primary key value for {pkMember.ColumnName} cannot be null in domain at index {i}");

                var (pkValue, pkType) = NormalizeForMySqlConnector(pkVal);
                var pkParamObj = new MySqlParameter(pkParam, pkValue);
                if (pkType.HasValue) pkParamObj.MySqlDbType = pkType.Value;
                parameters.Add(pkParamObj);
                pkConditions.Add($"{pkMember.ColumnName} = {pkParam}");
            }

            sql.Append(
                $"UPDATE {tableName} SET {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", pkConditions)};");
        }

        return (sql.ToString(), parameters);
    }


    public static (string CommandText, List<MySqlParameter> Parameters) ToMySqlParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        var tableName = meta.TableName;
        if (string.IsNullOrEmpty(tableName))
            throw new Exception($"Type {type.Name} is missing TableLoaderAttribute");

        var parameters = new List<MySqlParameter>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 24);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var cols = new List<string>(meta.Fields.Count);
            var paramNames = new List<string>(meta.Fields.Count);
            var updateSetClauses = new List<string>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                {
                    continue;
                }

                var (val, npgType) = NormalizeForMySqlConnector(raw);
                string param = $"@p_{i}_{field.ColumnName}";

                cols.Add($"`{field.ColumnName}`");
                paramNames.Add(param);
                if (!field.IsPrimaryKey)
                    updateSetClauses.Add($"`{field.ColumnName}` = __npon_new.`{field.ColumnName}`");

                var p = new MySqlParameter(param, val ?? DBNull.Value);
                if (npgType.HasValue) p.MySqlDbType = npgType.Value;
                parameters.Add(p);
            }

            if (cols.Count == 0) continue;

            if (updateSetClauses.Count == 0)
            {
                string firstPk = meta.PrimaryKeys[0].ColumnName;
                updateSetClauses.Add($"`{firstPk}` = `{firstPk}`");
            }

            sql.Append($"INSERT INTO `{tableName}` ({string.Join(", ", cols)}) VALUES ({string.Join(", ", paramNames)}) AS __npon_new");
            sql.Append(" ON DUPLICATE KEY UPDATE ");
            sql.Append(string.Join(", ", updateSetClauses));
            sql.Append(';');
        }

        return (sql.ToString(), parameters);
    }


    public static (string CommandText, List<MySqlParameter> Parameters) ToMySqlParamsDelete(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        var parameters = new List<MySqlParameter>(domains.Count * meta.PrimaryKeys.Count);
        var sql = new StringBuilder(domains.Count * 32);

        var tableName = meta.TableName;
        sql.Append($"DELETE FROM {tableName} WHERE ");

        var whereClauses = new List<string>(domains.Count);
        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var pkConditions = new List<string>(meta.PrimaryKeys.Count);

            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParam = $"@pk_{i}_{j}";
                var raw = pkMember.FastGetter(domain);

                if (raw == null)
                {
                    if (isUseDefaultWhenNull)
                    {
                        object defaultVal = pkMember.MemberType.IsValueType
                            ? Activator.CreateInstance(pkMember.MemberType)!
                            : string.Empty;
                        raw = defaultVal;
                    }
                    else
                    {
                        continue;
                    }
                }

                var (val, npgType) = NormalizeForMySqlConnector(raw);
                var p = new MySqlParameter(pkParam, val);
                if (npgType.HasValue) p.MySqlDbType = npgType.Value;
                parameters.Add(p);
                pkConditions.Add($"{pkMember.ColumnName} = {pkParam}");
            }

            if (pkConditions.Count > 0)
            {
                whereClauses.Add($"({string.Join(" AND ", pkConditions)})");
            }
        }

        if (whereClauses.Count == 0)
            throw new Exception("No valid primary key conditions generated");

        sql.Append(string.Join(" OR ", whereClauses));

        return (sql.ToString(), parameters);
    }

    #region private

    private static (object? Value, MySqlDbType? DbType) NormalizeForMySqlConnector(object? raw)
    {
        return MySqlUtils.NormalizeForMySqlConnector(raw);
    }

    private static bool IsDefaultValue(object value, Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type) ?? type;

        if (!underlyingType.IsValueType)
            return false;

        if (underlyingType == typeof(Guid) && value is Guid g) return g == Guid.Empty;
        if (underlyingType == typeof(DateTime) && value is DateTime d) return d == DateTime.MinValue;

        return false;
    }

    #endregion private
}