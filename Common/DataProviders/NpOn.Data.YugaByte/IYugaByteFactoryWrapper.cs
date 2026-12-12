using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Npgsql;
using NpgsqlTypes;

namespace Common.Infrastructures.DbFactories.NpOn.YugaByteFactory;

public interface IYugaByteFactoryWrapper : IBulkCapableFactoryWrapper
{
    Task<INpOnWrapperResult?> BinaryCopy(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        IReadOnlyList<NpgsqlDbType>? columnTypes = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Typed BinaryCopy is not implemented by this IYugaByteFactoryWrapper.");

    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Interactive NpgsqlTransaction is not implemented by this IYugaByteFactoryWrapper.");
}
