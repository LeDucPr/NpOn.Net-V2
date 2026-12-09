using Common.Extensions.NpOn.BaseDbFactory.CommandBuilders;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Unified UDAL factory wrapper contract exposing CRUD, BulkCopy, BulkMerge, and CommandBuilder
/// across all database engines without engine-specific casting.
/// </summary>
public interface IBulkCapableFactoryWrapper : IDbFactoryWrapper, IBaseDbCommandBuilder
{
    Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain;
    Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain;
    Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain;
    Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain;
    Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand);
    Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName);
    Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName, CancellationToken cancellationToken)
        => BulkCopy(table, tableName);
    Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain;
    Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain;
}
