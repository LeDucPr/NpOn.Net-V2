using System.Data;
using System.Reflection;
using System.Reflection.Emit;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.NpOn.DuckDbExtCm.Results;

public class DuckDbCell<T> : NpOnCell<T>
{
    private static readonly DbType CachedDbType = DuckDbUtils.GetDbType(typeof(T));

    private DuckDbCell(object? value, DbType dbType, string sourceTypeName, bool isPrimaryKey)
        : base(value, dbType, sourceTypeName, isPrimaryKey)
    {
    }

    public static DuckDbCell<T> FromDuckDb(object? value, string sourceTypeName, bool isPrimaryKey)
    {
        return new DuckDbCell<T>(value, CachedDbType, sourceTypeName, isPrimaryKey);
    }
}

public static class DuckDbCellDynamicFactory
{
    private static readonly WrapperCacheStore<Type, Func<object?, string, bool, INpOnCell>> FactoryStore = new();

    public static INpOnCell Create(Type dotNetType, object? value, string sourceTypeName, bool isPrimaryKey)
    {
        var factory = FactoryStore.GetOrAdd(dotNetType, CreateFactory);
        return factory(value, sourceTypeName, isPrimaryKey);
    }

    private static Func<object?, string, bool, INpOnCell> CreateFactory(Type type)
    {
        var dynamicMethod = new DynamicMethod(
            $"CreateDuckDbCell_{type.Name}",
            typeof(INpOnCell),
            [typeof(object), typeof(string), typeof(bool)],
            typeof(DuckDbCellDynamicFactory).Module,
            true);

        var cellType = typeof(DuckDbCell<>).MakeGenericType(type);
        var fromDuckDbMethod = cellType.GetMethod(
            nameof(DuckDbCell<object>.FromDuckDb),
            BindingFlags.Public | BindingFlags.Static,
            null,
            [typeof(object), typeof(string), typeof(bool)],
            null);

        if (fromDuckDbMethod == null)
            throw new InvalidOperationException($"Could not find method FromDuckDb on type {cellType.Name}");

        var il = dynamicMethod.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, fromDuckDbMethod);
        il.Emit(OpCodes.Ret);

        return (Func<object?, string, bool, INpOnCell>)dynamicMethod.CreateDelegate(
            typeof(Func<object?, string, bool, INpOnCell>));
    }
}
