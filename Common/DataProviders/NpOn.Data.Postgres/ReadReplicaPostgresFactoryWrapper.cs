using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Npgsql;
using NpgsqlTypes;

namespace Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

/// <summary>
/// Opt-in Decorator wrapping a Primary <see cref="IPostgresFactoryWrapper"/> with Read-Replica routing.
/// Pure read commands (<c>EDbAccessMode.Read</c> / <c>EQueryAccessMode.Read</c>) route across healthy replicas;
/// all writes, BinaryCopy, interactive transactions, Saga OCC/Outbox, and unclassified queries stay strictly on Primary.
/// </summary>
public sealed class ReadReplicaPostgresFactoryWrapper
    : ReadReplicaFactoryWrapperDecoratorBase<IPostgresFactoryWrapper>,
      IPostgresFactoryWrapper,
      IPostgresReadFactoryWrapper
{
    public ReadReplicaPostgresFactoryWrapper(
        IPostgresFactoryWrapper primary,
        ReadReplicaExecutor replicaExecutor)
        : base(primary, replicaExecutor)
    {
    }

    public Task<INpOnWrapperResult?> BinaryCopy(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        IReadOnlyList<NpgsqlDbType>? columnTypes = null,
        CancellationToken cancellationToken = default)
        => Primary.BinaryCopy(tableName, columns, rows, columnTypes, cancellationToken);

    public Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
        => Primary.ExecuteInTransactionAsync(action, cancellationToken);
}
