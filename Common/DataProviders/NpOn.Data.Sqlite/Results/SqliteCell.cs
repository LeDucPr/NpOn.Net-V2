using System.Data;
using System.Reflection;
using System.Reflection.Emit;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.NpOn.SqliteExtCm.Results;

public class SqliteCell<T> : NpOnCell<T>
{
    private static readonly DbType CachedDbType = SqliteUtils.GetDbType(typeof(T));

    private SqliteCell(object? value, DbType dbType, string sourceTypeName, bool isPrimaryKey)
        : base(value, dbType, sourceTypeName, isPrimaryKey)
    {
    }

    public static SqliteCell<T> FromSqlite(object? value, string sourceTypeName, bool isPrimaryKey)
    {
        return new SqliteCell<T>(value, CachedDbType, sourceTypeName, isPrimaryKey);
    }
}

public static class SqliteCellDynamicFactory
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
            $"CreateSqliteCell_{type.Name}",
            typeof(INpOnCell),
            [typeof(object), typeof(string), typeof(bool)],
            typeof(SqliteCellDynamicFactory).Module,
            true);

        var cellType = typeof(SqliteCell<>).MakeGenericType(type);
        var fromSqliteMethod = cellType.GetMethod(
            nameof(SqliteCell<object>.FromSqlite),
            BindingFlags.Public | BindingFlags.Static,
            null,
            [typeof(object), typeof(string), typeof(bool)],
            null);

        if (fromSqliteMethod == null)
            throw new InvalidOperationException($"Could not find method FromSqlite on type {cellType.Name}");

        var il = dynamicMethod.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, fromSqliteMethod);
        il.Emit(OpCodes.Ret);

        return (Func<object?, string, bool, INpOnCell>)dynamicMethod.CreateDelegate(
            typeof(Func<object?, string, bool, INpOnCell>));
    }
}
