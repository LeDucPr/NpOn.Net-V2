using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

/// <summary>
/// Opt-in Decorator wrapping a Primary <see cref="IClickHouseFactoryWrapper"/> with Read-Replica routing.
/// </summary>
public sealed class ReadReplicaClickHouseFactoryWrapper
    : ReadReplicaFactoryWrapperDecoratorBase<IClickHouseFactoryWrapper>,
      IClickHouseFactoryWrapper,
      IClickHouseReadFactoryWrapper
{
    public ReadReplicaClickHouseFactoryWrapper(
        IClickHouseFactoryWrapper primary,
        ReadReplicaExecutor replicaExecutor)
        : base(primary, replicaExecutor)
    {
    }

    public Task<INpOnWrapperResult?> QueryReplacingMergeTreeFinalAsync(
        string tableName,
        IReadOnlyList<string> columns,
        string? whereClause = null,
        string versionColumn = "version",
        string? isDeletedColumn = "is_deleted",
        bool useArgMax = false,
        string? primaryKeyColumn = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string sql = ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
            tableName, columns, whereClause, versionColumn, isDeletedColumn, useArgMax, primaryKeyColumn);
        var cmd = new NpOnDbCommand(EDb.ClickHouse, sql, []).WithAccessMode(EDbAccessMode.Read);
        return ReplicaExecutor.ExecuteOnReplicaAsync(cmd);
    }

    public Task<INpOnWrapperResult?> BulkAppendVersionsAsync<T>(
        IEnumerable<T> domains,
        bool isUseDefaultWhenNull = false,
        CancellationToken cancellationToken = default) where T : BaseDomain
        => Primary.BulkAppendVersionsAsync(domains, isUseDefaultWhenNull, cancellationToken);
}
