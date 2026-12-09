using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.NpOn.CassandraExtCm.Results;

namespace Common.Infrastructures.DbFactories.NpOn.CassandraFactory;

public static class BaseDomainExtensions
{
    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToCassandraParamsInsert(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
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

        var parameters = new List<INpOnDbCommandParam>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 20);

        if (domains.Count > 1) sql.Append("BEGIN BATCH ");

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

                cols.Add(field.ColumnName);
                paramNames.Add("?");

                var (val, cassType) = CassandraUtils.NormalizeForCassandra(raw);
                parameters.Add(new NpOnDbCommandParam<ECassandraDbType>
                {
                    ParamName = $"p_{i}_{cols.Count}",
                    ParamValue = val ?? DBNull.Value,
                    ParamType = cassType ?? ECassandraDbType.Unknown
                });
            }

            if (cols.Count == 0) continue;

            sql.Append($"INSERT INTO {meta.TableName} ({string.Join(",", cols)}) VALUES ({string.Join(",", paramNames)}); ");
        }

        if (domains.Count > 1) sql.Append("APPLY BATCH;");

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToCassandraParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        var tableName = meta.TableName;
        var parameters = new List<INpOnDbCommandParam>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 20);

        if (domains.Count > 1) sql.Append("BEGIN BATCH ");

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

                setClauses.Add($"{field.ColumnName} = ?");
                var (val, cassType) = CassandraUtils.NormalizeForCassandra(raw);
                parameters.Add(new NpOnDbCommandParam<ECassandraDbType>
                {
                    ParamName = $"v_{i}_{field.ColumnName}",
                    ParamValue = val ?? DBNull.Value,
                    ParamType = cassType ?? ECassandraDbType.Unknown
                });
            }

            if (setClauses.Count == 0) continue;

            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                var pkVal = pkMember.FastGetter(domain);
                if (pkVal == null)
                    throw new Exception($"Primary key value for {pkMember.ColumnName} cannot be null");

                var (pkValue, pkType) = CassandraUtils.NormalizeForCassandra(pkVal);
                pkConditions.Add($"{pkMember.ColumnName} = ?");
                parameters.Add(new NpOnDbCommandParam<ECassandraDbType>
                {
                    ParamName = $"pk_{i}_{pkMember.ColumnName}",
                    ParamValue = pkValue ?? DBNull.Value,
                    ParamType = pkType ?? ECassandraDbType.Unknown
                });
            }

            sql.Append($"UPDATE {tableName} SET {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", pkConditions)}; ");
        }

        if (domains.Count > 1) sql.Append("APPLY BATCH;");

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToCassandraParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        return ToCassandraParamsInsert(domains, isUseDefaultWhenNull);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToCassandraParamsDelete(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        var parameters = new List<INpOnDbCommandParam>(domains.Count * meta.PrimaryKeys.Count);
        var sql = new StringBuilder(domains.Count * 48);
        var tableName = meta.TableName;

        if (domains.Count > 1) sql.Append("BEGIN BATCH ");

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var pkConditions = new List<string>(meta.PrimaryKeys.Count);

            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                var raw = pkMember.FastGetter(domain);

                if (raw == null)
                {
                    if (isUseDefaultWhenNull)
                    {
                        raw = pkMember.MemberType.IsValueType ? Activator.CreateInstance(pkMember.MemberType)! : string.Empty;
                    }
                    else
                    {
                        continue;
                    }
                }

                var (pkValue, pkType) = CassandraUtils.NormalizeForCassandra(raw);
                pkConditions.Add($"{pkMember.ColumnName} = ?");
                parameters.Add(new NpOnDbCommandParam<ECassandraDbType>
                {
                    ParamName = $"pk_{i}_{pkMember.ColumnName}",
                    ParamValue = pkValue ?? DBNull.Value,
                    ParamType = pkType ?? ECassandraDbType.Unknown
                });
            }

            if (pkConditions.Count > 0)
            {
                sql.Append($"DELETE FROM {tableName} WHERE {string.Join(" AND ", pkConditions)}; ");
            }
        }

        if (domains.Count > 1) sql.Append("APPLY BATCH;");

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
