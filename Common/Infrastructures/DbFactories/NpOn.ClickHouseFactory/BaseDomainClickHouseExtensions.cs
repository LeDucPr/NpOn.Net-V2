using System.Buffers;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

public static class BaseDomainClickHouseExtensions
{
    private sealed record ClickHouseBulkSchema(
        string TableName,
        string[] ColumnNames,
        Func<object, object?[]> RowExtractor);

    private static readonly ConcurrentDictionary<Type, ClickHouseBulkSchema> BulkSchemaCache = new();
    private static readonly MethodInfo CoalesceStringMethod =
        typeof(BaseDomainClickHouseExtensions).GetMethod(nameof(CoalesceString), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static string CoalesceString(string? value) => value ?? string.Empty;

    /// <summary>
    /// Extracts table metadata and row arrays using a cached Dynamic IL Emit delegate (zero reflection on hot-path)
    /// for native ClickHouseBulkCopy RowBinary streaming.
    /// </summary>
    public static (string TableName, string[] ColumnNames, object?[][] Rows) ToClickHouseBulkRows<T>(
        this IReadOnlyList<T> domains) where T : BaseDomain
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Empty domain list", nameof(domains));

        Type runtimeType = domains[0].GetType();
        var schema = BulkSchemaCache.GetOrAdd(runtimeType, BuildBulkSchema);
        var extractor = schema.RowExtractor;
        var rows = new object?[domains.Count][];

        for (int i = 0; i < domains.Count; i++)
        {
            rows[i] = extractor(domains[i]);
        }

        return (schema.TableName, schema.ColumnNames, rows);
    }

    private static ClickHouseBulkSchema BuildBulkSchema(Type type)
    {
        var tableAttr = type.GetCustomAttribute<TableLoaderAttribute>(inherit: true)
                        ?? throw new InvalidOperationException($"Type {type.Name} is missing [TableLoader] attribute.");

        var mappedMembers = GetFieldMappedMembers(type);
        if (mappedMembers.Count == 0)
            throw new InvalidOperationException($"Type {type.Name} has no [Field] mapped members.");

        string[] columnNames = new string[mappedMembers.Count];
        for (int i = 0; i < mappedMembers.Count; i++)
        {
            columnNames[i] = mappedMembers[i].ColumnName;
        }

        var dm = new DynamicMethod(
            $"ChBulkExtract_{type.Name}_{Guid.NewGuid():N}",
            typeof(object?[]),
            [typeof(object)],
            type.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        LocalBuilder typedLocal = il.DeclareLocal(type);
        LocalBuilder arrLocal = il.DeclareLocal(typeof(object?[]));

        // var typed = (T)obj;
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, type);
        il.Emit(OpCodes.Stloc, typedLocal);

        // var arr = new object?[columnCount];
        il.Emit(OpCodes.Ldc_I4, mappedMembers.Count);
        il.Emit(OpCodes.Newarr, typeof(object));
        il.Emit(OpCodes.Stloc, arrLocal);

        for (int i = 0; i < mappedMembers.Count; i++)
        {
            var (_, member, memberType) = mappedMembers[i];

            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldloc, typedLocal);

            if (member is PropertyInfo prop)
            {
                var getter = prop.GetGetMethod(nonPublic: true)
                             ?? throw new InvalidOperationException($"Property {type.Name}.{prop.Name} has no getter.");
                il.Emit(getter.IsVirtual ? OpCodes.Callvirt : OpCodes.Call, getter);
            }
            else if (member is FieldInfo field)
            {
                il.Emit(OpCodes.Ldfld, field);
            }

            if (memberType == typeof(string))
            {
                il.Emit(OpCodes.Call, CoalesceStringMethod);
            }
            else if (memberType.IsEnum)
            {
                // Box using the underlying primitive integer type (byte/short/int/long) for ClickHouse RowBinary.
                Type underlying = Enum.GetUnderlyingType(memberType);
                il.Emit(OpCodes.Box, underlying);
            }
            else if (Nullable.GetUnderlyingType(memberType) is { IsEnum: true } nullableEnum)
            {
                LocalBuilder nullEnumLocal = il.DeclareLocal(memberType);
                Label isNullLabel = il.DefineLabel();
                Label doneLabel = il.DefineLabel();

                il.Emit(OpCodes.Stloc, nullEnumLocal);
                il.Emit(OpCodes.Ldloca, nullEnumLocal);
                il.Emit(OpCodes.Call, memberType.GetProperty("HasValue")!.GetGetMethod()!);
                il.Emit(OpCodes.Brfalse_S, isNullLabel);

                il.Emit(OpCodes.Ldloca, nullEnumLocal);
                il.Emit(OpCodes.Call, memberType.GetProperty("Value")!.GetGetMethod()!);
                il.Emit(OpCodes.Box, Enum.GetUnderlyingType(nullableEnum));
                il.Emit(OpCodes.Br_S, doneLabel);

                il.MarkLabel(isNullLabel);
                il.Emit(OpCodes.Ldnull);

                il.MarkLabel(doneLabel);
            }
            else if (memberType.IsValueType)
            {
                il.Emit(OpCodes.Box, memberType);
            }

            il.Emit(OpCodes.Stelem_Ref);
        }

        il.Emit(OpCodes.Ldloc, arrLocal);
        il.Emit(OpCodes.Ret);

        var extractor = (Func<object, object?[]>)dm.CreateDelegate(typeof(Func<object, object?[]>));
        return new ClickHouseBulkSchema(tableAttr.TableName, columnNames, extractor);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToClickHouseParamsInsert(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (string.IsNullOrWhiteSpace(meta.TableName))
            throw new Exception("Invalid table attribute");

        if (meta.Fields.Count == 0)
            throw new Exception($"Type {type.Name} has no [Field] mapped members");

        int rowCount = domains.Count;
        int colCount = meta.Fields.Count;
        var rowValues = ArrayPool<object?[]>.Shared.Rent(rowCount);
        var colHasValue = new bool[colCount];
        var rowHasValue = new bool[rowCount];

        try
        {
            for (int i = 0; i < rowCount; i++)
            {
                var values = ArrayPool<object?>.Shared.Rent(colCount);
                rowValues[i] = values;
                var domain = domains[i];

                for (int c = 0; c < colCount; c++)
                {
                    var field = meta.Fields[c];
                    var raw = field.FastGetter(domain);
                    values[c] = raw;

                    if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType)))
                    {
                        continue;
                    }

                    colHasValue[c] = true;
                    rowHasValue[i] = true;
                }
            }

            var activeColIndices = new List<int>(colCount);
            for (int c = 0; c < colCount; c++)
            {
                if (colHasValue[c])
                    activeColIndices.Add(c);
            }

            if (activeColIndices.Count == 0)
                return (string.Empty, new List<INpOnDbCommandParam>());

            var parameters = new List<INpOnDbCommandParam>(rowCount * activeColIndices.Count);
            var sql = new StringBuilder(rowCount * activeColIndices.Count * 10 + 128);

            sql.Append("INSERT INTO ");
            sql.Append(meta.TableName);
            sql.Append(" (");
            for (int k = 0; k < activeColIndices.Count; k++)
            {
                if (k > 0) sql.Append(',');
                sql.Append('"');
                sql.Append(meta.Fields[activeColIndices[k]].ColumnName);
                sql.Append('"');
            }
            sql.Append(") VALUES ");

            bool firstRow = true;
            for (int i = 0; i < rowCount; i++)
            {
                if (!rowHasValue[i]) continue;

                if (!firstRow) sql.Append(", ");
                firstRow = false;

                sql.Append('(');
                var values = rowValues[i];
                for (int k = 0; k < activeColIndices.Count; k++)
                {
                    if (k > 0) sql.Append(',');
                    int colIdx = activeColIndices[k];
                    var val = values[colIdx];
                    var memberType = meta.Fields[colIdx].MemberType;

                    if (val == null)
                    {
                        if (memberType == typeof(string))
                        {
                            val = string.Empty;
                        }
                        else if (Nullable.GetUnderlyingType(memberType) != null || !memberType.IsValueType)
                        {
                            sql.Append("NULL");
                            continue;
                        }
                        else
                        {
                            val = Activator.CreateInstance(memberType)!;
                        }
                    }

                    string paramName = $"p_{i}_{k}";
                    sql.Append('@');
                    sql.Append(paramName);

                    parameters.Add(new NpOnDbCommandParam<EClickHouseDbType>
                    {
                        ParamName = paramName,
                        ParamValue = val,
                        ParamType = EClickHouseDbType.Unknown
                    });
                }
                sql.Append(')');
            }

            sql.Append(';');
            return (sql.ToString(), parameters);
        }
        finally
        {
            for (int i = 0; i < rowCount; i++)
            {
                if (rowValues[i] != null)
                {
                    ArrayPool<object?>.Shared.Return(rowValues[i], clearArray: true);
                    rowValues[i] = null!;
                }
            }
            ArrayPool<object?[]>.Shared.Return(rowValues, clearArray: true);
        }
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToClickHouseParamsUpdate(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        if (domains == null || domains.Count == 0)
            throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0) throw new Exception($"Type {type.Name} has no primary key");
        if (string.IsNullOrWhiteSpace(meta.TableName)) throw new Exception("Invalid table attribute");

        var parameters = new List<INpOnDbCommandParam>(domains.Count * meta.Fields.Count);
        var sql = new StringBuilder(domains.Count * meta.Fields.Count * 24);

        for (int i = 0; i < domains.Count; i++)
        {
            var domain = domains[i];
            var setClauses = new List<string>(meta.NonPrimaryKeyFields.Count);

            for (int f = 0; f < meta.NonPrimaryKeyFields.Count; f++)
            {
                var field = meta.NonPrimaryKeyFields[f];
                var raw = field.FastGetter(domain);
                if (!isUseDefaultWhenNull && (raw == null || IsDefaultValue(raw, field.MemberType))) continue;

                string paramName = $"v_{i}_{field.ColumnName.Replace(" ", "_")}";
                parameters.Add(new NpOnDbCommandParam<EClickHouseDbType>
                {
                    ParamName = paramName,
                    ParamValue = raw ?? DBNull.Value,
                    ParamType = EClickHouseDbType.Unknown
                });

                setClauses.Add($"\"{field.ColumnName}\" = @{paramName}");
            }

            if (setClauses.Count == 0) continue;

            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParamName = $"pk_{i}_{j}";
                var pkVal = pkMember.FastGetter(domain);
                if (pkVal == null) throw new Exception($"Primary key for {pkMember.ColumnName} cannot be null");

                parameters.Add(new NpOnDbCommandParam<EClickHouseDbType>
                {
                    ParamName = pkParamName,
                    ParamValue = pkVal,
                    ParamType = EClickHouseDbType.Unknown
                });
                pkConditions.Add($"\"{pkMember.ColumnName}\" = @{pkParamName}");
            }

            // ClickHouse Mutation Syntax
            sql.Append($"ALTER TABLE {meta.TableName} UPDATE {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", pkConditions)}; ");
        }

        return (sql.ToString(), parameters);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToClickHouseParamsMerge(
        this List<BaseDomain> domains, bool isUseDefaultWhenNull = false)
    {
        return ToClickHouseParamsInsert(domains, isUseDefaultWhenNull);
    }

    public static (string CommandText, List<INpOnDbCommandParam> Parameters) ToClickHouseParamsDelete(
        this List<BaseDomain> domains)
    {
        if (domains == null || domains.Count == 0) throw new Exception("Empty domain list");

        var type = domains[0].GetType();
        var meta = DomainMetadataCache.GetCompiledEntity(type);
        if (meta.PrimaryKeys.Count == 0) throw new Exception($"Type {type.Name} has no primary key");
        if (string.IsNullOrWhiteSpace(meta.TableName)) throw new Exception("Invalid table attribute");

        var parameters = new List<INpOnDbCommandParam>(domains.Count * meta.PrimaryKeys.Count);
        var sql = new StringBuilder(domains.Count * 48);

        foreach (var domain in domains)
        {
            var pkConditions = new List<string>(meta.PrimaryKeys.Count);
            for (int j = 0; j < meta.PrimaryKeys.Count; j++)
            {
                var pkMember = meta.PrimaryKeys[j];
                string pkParamName = $"pk_{parameters.Count}";
                var raw = pkMember.FastGetter(domain);
                if (raw == null) continue;

                parameters.Add(new NpOnDbCommandParam<EClickHouseDbType>
                {
                    ParamName = pkParamName,
                    ParamValue = raw,
                    ParamType = EClickHouseDbType.Unknown
                });
                pkConditions.Add($"\"{pkMember.ColumnName}\" = @{pkParamName}");
            }

            if (pkConditions.Count > 0)
            {
                sql.Append($"ALTER TABLE {meta.TableName} DELETE WHERE {string.Join(" AND ", pkConditions)}; ");
            }
        }

        return (sql.ToString(), parameters);
    }

    private static List<(string ColumnName, MemberInfo Member, Type MemberType)> GetFieldMappedMembers(Type type)
    {
        var list = new List<(string, MemberInfo, Type)>();
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetGetMethod(nonPublic: true) == null)
                continue;
            var fa = p.GetCustomAttributes(true).OfType<FieldAttribute>().FirstOrDefault();
            if (fa != null && !string.IsNullOrWhiteSpace(fa.FieldName)) list.Add((fa.FieldName, p, p.PropertyType));
        }
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var fa = f.GetCustomAttributes(true).OfType<FieldAttribute>().FirstOrDefault();
            if (fa != null && !string.IsNullOrWhiteSpace(fa.FieldName)) list.Add((fa.FieldName, f, f.FieldType));
        }
        return list;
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
