using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using System.Reflection.Emit;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;

namespace Common.Extensions.NpOn.BaseDbFactory.Bulk;

/// <summary>
/// Shared Dynamic IL Emit bulk row extractor for all UDAL database factories
/// (ClickHouseBulkCopy, Postgres/YugaByte NpgsqlBinaryImporter, MSSQL SqlBulkCopy,
/// MySQL MySqlBulkCopy, DuckDB Appender, Cassandra Prepared Async Fan-out).
/// Zero reflection on the hot path: compiles and caches a <see cref="DynamicMethod"/> per entity type.
/// </summary>
public static class BulkDomainRowExtractor
{
    public sealed record CompiledBulkSchema(
        string TableName,
        string[] ColumnNames,
        string[] PrimaryKeyColumns,
        Type[] ColumnTypes,
        Func<object, object?[]> RowExtractor,
        Func<object, object?[]> RowExtractorCoalescedStrings);

    private static readonly ConcurrentDictionary<Type, CompiledBulkSchema> SchemaCache = new();

    private static readonly MethodInfo CoalesceStringMethod =
        typeof(BulkDomainRowExtractor).GetMethod(nameof(CoalesceString), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static string CoalesceString(string? value) => value ?? string.Empty;

    /// <summary>
    /// Gets or compiles the cached Dynamic IL Emit schema for <paramref name="type"/>.
    /// </summary>
    public static CompiledBulkSchema GetOrCompileSchema(Type type) =>
        SchemaCache.GetOrAdd(type, BuildSchema);

    /// <summary>
    /// Extracts table name, column names, and row arrays from a domain batch using cached IL Emit delegates.
    /// When <paramref name="isUseDefaultWhenNull"/> is false and <paramref name="pruneAllDefaultColumns"/> is true,
    /// columns that are null/default across EVERY row in the batch are omitted so DB column DEFAULTs apply.
    /// </summary>
    public static (string TableName, string[] ColumnNames, object?[][] Rows) Extract<T>(
        IReadOnlyList<T> domains,
        bool isUseDefaultWhenNull = false,
        bool coalesceNullStringsToEmpty = false,
        bool pruneAllDefaultColumns = false) where T : BaseDomain
    {
        if (domains == null || domains.Count == 0)
            throw new ArgumentException("Domain batch cannot be empty.", nameof(domains));

        Type runtimeType = domains[0].GetType();
        var schema = GetOrCompileSchema(runtimeType);
        var extractor = coalesceNullStringsToEmpty
            ? schema.RowExtractorCoalescedStrings
            : schema.RowExtractor;

        int rowCount = domains.Count;
        int colCount = schema.ColumnNames.Length;
        var fullRows = new object?[rowCount][];

        for (int i = 0; i < rowCount; i++)
        {
            fullRows[i] = extractor(domains[i]);
        }

        if (!pruneAllDefaultColumns || isUseDefaultWhenNull)
        {
            return (schema.TableName, schema.ColumnNames, fullRows);
        }

        // Identify columns that have at least one non-null/non-default value in the batch
        var activeIndices = new List<int>(colCount);
        for (int c = 0; c < colCount; c++)
        {
            Type colType = schema.ColumnTypes[c];
            bool anyNonDefault = false;
            for (int r = 0; r < rowCount; r++)
            {
                object? val = fullRows[r][c];
                if (val != null && !IsDefaultValue(val, colType))
                {
                    anyNonDefault = true;
                    break;
                }
            }
            if (anyNonDefault)
            {
                activeIndices.Add(c);
            }
        }

        if (activeIndices.Count == colCount || activeIndices.Count == 0)
        {
            return (schema.TableName, schema.ColumnNames, fullRows);
        }

        int activeCount = activeIndices.Count;
        var prunedCols = new string[activeCount];
        for (int k = 0; k < activeCount; k++)
        {
            prunedCols[k] = schema.ColumnNames[activeIndices[k]];
        }

        var prunedRows = new object?[rowCount][];
        for (int r = 0; r < rowCount; r++)
        {
            var src = fullRows[r];
            var dst = new object?[activeCount];
            for (int k = 0; k < activeCount; k++)
            {
                dst[k] = src[activeIndices[k]];
            }
            prunedRows[r] = dst;
        }

        return (schema.TableName, prunedCols, prunedRows);
    }

    /// <summary>
    /// Extracts table name, column names, primary key columns, and row arrays using cached IL Emit delegates.
    /// Ideal for atomic Native Bulk MERGE (staging table + BulkCopy/Binary COPY + MERGE/ON CONFLICT).
    /// </summary>
    public static (string TableName, string[] ColumnNames, string[] PrimaryKeyColumns, object?[][] Rows) ExtractWithKeys<T>(
        IReadOnlyList<T> domains,
        bool isUseDefaultWhenNull = false,
        bool coalesceNullStringsToEmpty = false,
        bool pruneAllDefaultColumns = false) where T : BaseDomain
    {
        var (tableName, columnNames, rows) = Extract(
            domains, isUseDefaultWhenNull, coalesceNullStringsToEmpty, pruneAllDefaultColumns);
        var schema = GetOrCompileSchema(domains[0].GetType());
        return (tableName, columnNames, schema.PrimaryKeyColumns, rows);
    }

    private static CompiledBulkSchema BuildSchema(Type type)
    {
        string tableName = ResolveTableName(type);
        var mappedMembers = GetFieldMappedMembers(type);
        if (mappedMembers.Count == 0)
            throw new InvalidOperationException($"Type '{type.Name}' has no [Field] mapped members.");

        string[] columnNames = new string[mappedMembers.Count];
        Type[] columnTypes = new Type[mappedMembers.Count];
        var pkColumns = new List<string>();
        for (int i = 0; i < mappedMembers.Count; i++)
        {
            columnNames[i] = mappedMembers[i].ColumnName;
            columnTypes[i] = mappedMembers[i].MemberType;
            if (mappedMembers[i].IsPk)
                pkColumns.Add(mappedMembers[i].ColumnName);
        }

        var rawExtractor = EmitRowExtractor(type, mappedMembers, coalesceNullStrings: false);
        var coalescedExtractor = EmitRowExtractor(type, mappedMembers, coalesceNullStrings: true);

        return new CompiledBulkSchema(tableName, columnNames, pkColumns.ToArray(), columnTypes, rawExtractor, coalescedExtractor);
    }

    private static string ResolveTableName(Type type)
    {
        // 1. Check [TableLoader("...")] (resolved without adding an assembly dependency on HandleFlow)
        foreach (var attr in type.GetCustomAttributes(inherit: true))
        {
            var attrType = attr.GetType();
            if (string.Equals(attrType.Name, "TableLoaderAttribute", StringComparison.Ordinal) ||
                attrType.Name.StartsWith("TableLoaderAttribute`", StringComparison.Ordinal))
            {
                var prop = attrType.GetProperty("TableName", BindingFlags.Public | BindingFlags.Instance);
                if (prop?.GetValue(attr) is string tn && !string.IsNullOrWhiteSpace(tn))
                    return tn;
            }
        }

        // 2. Check standard [Table("...")]
        var tableAttr = type.GetCustomAttribute<TableAttribute>(inherit: true);
        if (tableAttr != null && !string.IsNullOrWhiteSpace(tableAttr.Name))
        {
            return string.IsNullOrWhiteSpace(tableAttr.Schema)
                ? tableAttr.Name
                : $"{tableAttr.Schema}.{tableAttr.Name}";
        }

        throw new InvalidOperationException(
            $"Type '{type.Name}' is missing [TableLoader(\"...\")] or [Table(\"...\")] attribute.");
    }

    private static bool HasPrimaryKeyAttribute(MemberInfo member)
    {
        foreach (var attr in member.GetCustomAttributes(inherit: true))
        {
            string name = attr.GetType().Name;
            if (string.Equals(name, "PkAttribute", StringComparison.Ordinal) ||
                string.Equals(name, "KeyAttribute", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static List<(string ColumnName, MemberInfo Member, Type MemberType, bool IsPk)> GetFieldMappedMembers(Type type)
    {
        var result = new List<(string, MemberInfo, Type, bool)>();
        var seenColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var fieldAttr = prop.GetCustomAttribute<FieldAttribute>();
            if (fieldAttr != null && prop.CanRead && seenColumns.Add(fieldAttr.FieldName))
            {
                result.Add((fieldAttr.FieldName, prop, prop.PropertyType, HasPrimaryKeyAttribute(prop)));
            }
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var fieldAttr = field.GetCustomAttribute<FieldAttribute>();
            if (fieldAttr != null && seenColumns.Add(fieldAttr.FieldName))
            {
                result.Add((fieldAttr.FieldName, field, field.FieldType, HasPrimaryKeyAttribute(field)));
            }
        }

        return result;
    }

    private static Func<object, object?[]> EmitRowExtractor(
        Type type,
        List<(string ColumnName, MemberInfo Member, Type MemberType, bool IsPk)> mappedMembers,
        bool coalesceNullStrings)
    {
        var dm = new DynamicMethod(
            $"NpOnBulkExtract_{(coalesceNullStrings ? "Coal_" : "")}{type.Name}_{Guid.NewGuid():N}",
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
            var (_, member, memberType, _) = mappedMembers[i];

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

            if (coalesceNullStrings && memberType == typeof(string))
            {
                il.Emit(OpCodes.Call, CoalesceStringMethod);
            }
            else if (memberType.IsEnum)
            {
                // Box using the underlying integer type (byte/short/int/long) so every DB driver receives a primitive integer.
                Type underlying = Enum.GetUnderlyingType(memberType);
                il.Emit(OpCodes.Box, underlying);
            }
            else if (Nullable.GetUnderlyingType(memberType) is { IsEnum: true } nullableEnum)
            {
                // Nullable<TEnum>: unbox/convert to Nullable<underlying> or box directly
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

        return (Func<object, object?[]>)dm.CreateDelegate(typeof(Func<object, object?[]>));
    }

    private static bool IsDefaultValue(object value, Type memberType)
    {
        Type effectiveType = Nullable.GetUnderlyingType(memberType) ?? memberType;
        if (effectiveType == typeof(string))
            return string.IsNullOrEmpty(value as string);
        if (effectiveType == typeof(Guid))
            return value is Guid g && g == Guid.Empty;
        if (effectiveType == typeof(DateTime))
            return value is DateTime dt && dt == default;
        if (effectiveType == typeof(DateTimeOffset))
            return value is DateTimeOffset dto && dto == default;
        if (effectiveType.IsEnum)
        {
            Type underlying = Enum.GetUnderlyingType(effectiveType);
            object zero = Activator.CreateInstance(underlying)!;
            return Equals(value, zero);
        }
        if (effectiveType.IsValueType)
        {
            object? def = Activator.CreateInstance(effectiveType);
            return Equals(value, def);
        }
        return false;
    }
}
