using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.HandleFlow.Attributes;

namespace Common.Extensions.NpOn.CommonBaseDomain;

public class DomainMetadata
{
    public string TableName { get; set; } = "";
    public List<string> ColumnNames { get; set; } = new();
    public List<Func<BaseDomain, object?>> Getters { get; set; } = new();
    public List<string> PrimaryKeys { get; set; } = new(); //  PK
    public List<Func<BaseDomain, object?>> PrimaryKeyGetters { get; set; } = new(); // Getter PK
}

public sealed record CompiledDomainField(
    string ColumnName,
    Type MemberType,
    bool IsPrimaryKey,
    Func<object, object?> FastGetter);

public sealed class CompiledDomainEntity
{
    public Type EntityType { get; init; } = null!;
    public string? TableName { get; init; }
    public IReadOnlyList<CompiledDomainField> Fields { get; init; } = [];
    public IReadOnlyList<CompiledDomainField> PrimaryKeys { get; init; } = [];
    public IReadOnlyList<CompiledDomainField> NonPrimaryKeyFields { get; init; } = [];
}

public static class DomainMetadataCache
{
    private static readonly ConditionalWeakTable<Type, DomainMetadata> _cache = new();
    private static readonly ConcurrentDictionary<Type, CompiledDomainEntity> _compiledEntityCache = new();

    public static DomainMetadata GetMetadata(Type type)
    {
        if (_cache.TryGetValue(type, out var meta))
            return meta;

        meta = BuildMetadata(type);
        _cache.Add(type, meta);
        return meta;
    }

    public static CompiledDomainEntity GetCompiledEntity(Type type) =>
        _compiledEntityCache.GetOrAdd(type, BuildCompiledEntity);

    private static DomainMetadata BuildMetadata(Type type)
    {
        var meta = new DomainMetadata();

        // Table attribute
        var tableAttr = type.GetCustomAttributes(typeof(TableLoaderAttribute), true)
            .FirstOrDefault() as TableLoaderAttribute
            ?? throw new Exception($"Missing TableLoaderAttribute on {type.Name}");

        meta.TableName = tableAttr.TableName;

        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);

        foreach (var p in props)
        {
            if (p.GetGetMethod(nonPublic: true) == null)
                continue;

            if (p.GetCustomAttributes(typeof(FieldAttribute), true).FirstOrDefault() is FieldAttribute f)
            {
                var getter = CompileTypedGetter<BaseDomain>(type, p, unboxEnumsToUnderlying: false);
                meta.ColumnNames.Add(f.FieldName);
                meta.Getters.Add(getter);

                if (p.GetCustomAttributes(typeof(PkAttribute), true).Any())
                {
                    meta.PrimaryKeys.Add(f.FieldName);
                    meta.PrimaryKeyGetters.Add(getter);
                }
            }
        }

        foreach (var f in fields)
        {
            if (f.GetCustomAttributes(typeof(FieldAttribute), true).FirstOrDefault() is FieldAttribute fa)
            {
                var getter = CompileTypedGetter<BaseDomain>(type, f, unboxEnumsToUnderlying: false);
                meta.ColumnNames.Add(fa.FieldName);
                meta.Getters.Add(getter);

                if (f.GetCustomAttributes(typeof(PkAttribute), true).Any())
                {
                    meta.PrimaryKeys.Add(fa.FieldName);
                    meta.PrimaryKeyGetters.Add(getter);
                }
            }
        }

        return meta;
    }

    private static CompiledDomainEntity BuildCompiledEntity(Type type)
    {
        var tableAttr = type.GetCustomAttributes(typeof(TableLoaderAttribute), true)
            .FirstOrDefault() as TableLoaderAttribute;

        var fields = new List<CompiledDomainField>();

        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetGetMethod(nonPublic: true) == null)
                continue;

            if (p.GetCustomAttributes(typeof(FieldAttribute), true).FirstOrDefault() is FieldAttribute fa &&
                !string.IsNullOrWhiteSpace(fa.FieldName))
            {
                bool isPk = p.GetCustomAttributes(typeof(PkAttribute), true).Any();
                var getter = CompileObjectGetter(type, p, unboxEnumsToUnderlying: true);
                fields.Add(new CompiledDomainField(fa.FieldName, p.PropertyType, isPk, getter));
            }
        }

        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (f.GetCustomAttributes(typeof(FieldAttribute), true).FirstOrDefault() is FieldAttribute fa &&
                !string.IsNullOrWhiteSpace(fa.FieldName))
            {
                bool isPk = f.GetCustomAttributes(typeof(PkAttribute), true).Any();
                var getter = CompileObjectGetter(type, f, unboxEnumsToUnderlying: true);
                fields.Add(new CompiledDomainField(fa.FieldName, f.FieldType, isPk, getter));
            }
        }

        var pks = fields.Where(f => f.IsPrimaryKey).ToArray();
        var nonPks = fields.Where(f => !f.IsPrimaryKey).ToArray();

        return new CompiledDomainEntity
        {
            EntityType = type,
            TableName = tableAttr?.TableName,
            Fields = fields.ToArray(),
            PrimaryKeys = pks,
            NonPrimaryKeyFields = nonPks
        };
    }

    public static Func<object, object?> CompileObjectGetter(
        Type ownerType,
        MemberInfo member,
        bool unboxEnumsToUnderlying = true)
    {
        return CompileGetterCore<object>(ownerType, member, unboxEnumsToUnderlying);
    }

    private static Func<TTarget, object?> CompileTypedGetter<TTarget>(
        Type ownerType,
        MemberInfo member,
        bool unboxEnumsToUnderlying)
    {
        return CompileGetterCore<TTarget>(ownerType, member, unboxEnumsToUnderlying);
    }

    private static Func<TTarget, object?> CompileGetterCore<TTarget>(
        Type ownerType,
        MemberInfo member,
        bool unboxEnumsToUnderlying)
    {
        Type memberType;
        var dm = new DynamicMethod(
            $"NpOnDomainGet_{ownerType.Name}_{member.Name}_{Guid.NewGuid():N}",
            typeof(object),
            [typeof(TTarget)],
            ownerType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);

        if (ownerType.IsValueType)
            il.Emit(OpCodes.Unbox, ownerType);
        else
            il.Emit(OpCodes.Castclass, ownerType);

        if (member is PropertyInfo prop)
        {
            var getMethod = prop.GetGetMethod(nonPublic: true)
                            ?? throw new InvalidOperationException($"Property {ownerType.Name}.{prop.Name} has no getter.");
            memberType = prop.PropertyType;
            il.Emit(!ownerType.IsValueType && getMethod.IsVirtual ? OpCodes.Callvirt : OpCodes.Call, getMethod);
        }
        else if (member is FieldInfo field)
        {
            memberType = field.FieldType;
            il.Emit(OpCodes.Ldfld, field);
        }
        else
        {
            throw new NotSupportedException($"Unsupported member type '{member.MemberType}' on {ownerType.Name}.{member.Name}.");
        }

        if (unboxEnumsToUnderlying && memberType.IsEnum)
        {
            il.Emit(OpCodes.Box, Enum.GetUnderlyingType(memberType));
        }
        else if (unboxEnumsToUnderlying && Nullable.GetUnderlyingType(memberType) is { IsEnum: true } nullableEnum)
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

        il.Emit(OpCodes.Ret);
        return (Func<TTarget, object?>)dm.CreateDelegate(typeof(Func<TTarget, object?>));
    }
}
