using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Infrastructures.NpOn.Neo4JExtCm.Results;

namespace Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;

public static class BaseDomainNeo4JExtensions
{
    public static (string CommandText, Dictionary<string, object?> Parameters) ToNeo4JParamsCreate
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
            var otherMeta = DomainMetadataCache.GetCompiledEntity(domains[i].GetType());
            if (!string.Equals(otherMeta.TableName, meta.TableName, StringComparison.Ordinal))
                throw new Exception("Invalid table attribute");
        }

        if (meta.Fields.Count == 0)
            throw new Exception($"Type {type.Name} has no [Field] mapped members");

        var parameters = new Dictionary<string, object?>();
        var cypher = new StringBuilder();
        var propsList = new List<Dictionary<string, object?>>(domains.Count);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var props = new Dictionary<string, object?>(meta.Fields.Count);
            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                    continue;

                props[field.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
            }
            if (props.Count > 0)
            {
                propsList.Add(props);
            }
        }

        if (propsList.Count == 0)
            return (string.Empty, parameters);

        string label = meta.TableName;
        parameters.Add("props", propsList);

        cypher.Append($"UNWIND $props AS prop CREATE (n:`{label}`) SET n = prop;");

        return (cypher.ToString(), parameters);
    }

    public static (string CommandText, Dictionary<string, object?> Parameters) ToNeo4JParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        string label = string.IsNullOrWhiteSpace(meta.TableName) ? type.Name : meta.TableName;

        var parameters = new Dictionary<string, object?>();
        var cypher = new StringBuilder();
        var updatesList = new List<Dictionary<string, object?>>(domains.Count);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var pks = new Dictionary<string, object?>(meta.PrimaryKeys.Count);
            var props = new Dictionary<string, object?>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (field.IsPrimaryKey)
                {
                    if (raw == null) throw new Exception("Primary key value cannot be null.");
                    pks[field.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
                }
                else
                {
                    if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                        continue;
                    props[field.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
                }
            }

            if (props.Count > 0)
            {
                updatesList.Add(new Dictionary<string, object?>
                {
                    ["pks"] = pks,
                    ["props"] = props
                });
            }
        }

        if (updatesList.Count == 0) return (string.Empty, parameters);

        parameters.Add("updates", updatesList);

        var matchConditions = string.Join(" AND ", meta.PrimaryKeys.Select(pk => $"n.`{pk.ColumnName}` = update.pks.`{pk.ColumnName}`"));
        cypher.Append($"UNWIND $updates AS update MATCH (n:`{label}`) WHERE {matchConditions} SET n += update.props;");

        return (cypher.ToString(), parameters);
    }

    public static (string CommandText, Dictionary<string, object?> Parameters) ToNeo4JParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        string label = string.IsNullOrWhiteSpace(meta.TableName) ? type.Name : meta.TableName;

        var parameters = new Dictionary<string, object?>();
        var cypher = new StringBuilder();
        var mergesList = new List<Dictionary<string, object?>>(domains.Count);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var pks = new Dictionary<string, object?>(meta.PrimaryKeys.Count);
            var allProps = new Dictionary<string, object?>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.Fields.Count; f++)
            {
                var field = meta.Fields[f];
                var raw = field.FastGetter(domain);
                if (field.IsPrimaryKey)
                {
                    pks[field.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
                }
                else if (isUseDefaultWhenNull || (raw != null && !IsDefaultValue(raw, field.MemberType)))
                {
                    allProps[field.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
                }
            }

            mergesList.Add(new Dictionary<string, object?> { ["pks"] = pks, ["props"] = allProps });
        }

        if (mergesList.Count == 0) return (string.Empty, parameters);

        parameters.Add("merges", mergesList);

        var mergeProperties = string.Join(", ", meta.PrimaryKeys.Select(pk => $"`{pk.ColumnName}`: merge.pks.`{pk.ColumnName}`"));
        cypher.Append($"UNWIND $merges AS merge MERGE (n:`{label}` {{ {mergeProperties} }}) SET n += merge.props;");

        return (cypher.ToString(), parameters);
    }

    public static (string CommandText, Dictionary<string, object?> Parameters) ToNeo4JParamsDelete(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0)
            throw new Exception($"Type {type.Name} has no primary key");

        string label = string.IsNullOrWhiteSpace(meta.TableName) ? type.Name : meta.TableName;

        var parameters = new Dictionary<string, object?>();
        var cypher = new StringBuilder();
        var deletesList = new List<Dictionary<string, object?>>(domains.Count);

        foreach (var domain in domains)
        {
            var pks = new Dictionary<string, object?>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pk = meta.PrimaryKeys[j];
                var raw = pk.FastGetter(domain);
                if (raw != null)
                {
                    pks[pk.ColumnName] = Neo4JUtils.NormalizeToCypherValue(raw);
                }
            }
            if (pks.Count == meta.PrimaryKeys.Count)
            {
                deletesList.Add(pks);
            }
        }

        if (deletesList.Count == 0) return (string.Empty, parameters);

        parameters.Add("deletes", deletesList);

        var matchConditions = string.Join(" AND ", meta.PrimaryKeys.Select(pk => $"n.`{pk.ColumnName}` = item.`{pk.ColumnName}`"));
        cypher.Append($"UNWIND $deletes AS item MATCH (n:`{label}`) WHERE {matchConditions} DETACH DELETE n;");

        return (cypher.ToString(), parameters);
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
