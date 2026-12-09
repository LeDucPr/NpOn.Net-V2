using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

public interface IClickHouseFactoryWrapper : IBulkCapableFactoryWrapper
{
    Task<INpOnWrapperResult?> QueryReplacingMergeTreeFinalAsync(
        string tableName,
        IReadOnlyList<string> columns,
        string? whereClause = null,
        string versionColumn = "version",
        string? isDeletedColumn = "is_deleted",
        bool useArgMax = false,
        string? primaryKeyColumn = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("ReplacingMergeTree FINAL query helper is not implemented by this IClickHouseFactoryWrapper.");

    Task<INpOnWrapperResult?> BulkAppendVersionsAsync<T>(
        IEnumerable<T> domains,
        bool isUseDefaultWhenNull = false,
        CancellationToken cancellationToken = default) where T : BaseDomain
        => BulkCopy(domains, isUseDefaultWhenNull);
}
