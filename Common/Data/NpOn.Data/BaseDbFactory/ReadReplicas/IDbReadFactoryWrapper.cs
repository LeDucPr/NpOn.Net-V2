using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Compile-time read-only factory contract exposing strictly read/query operations routed across
/// configured read-replica pools (with optional fallback to Primary).
/// </summary>
public interface IDbReadFactoryWrapper
{
    /// <summary>
    /// Returns the underlying database engine type.
    /// </summary>
    EDb GetDbType();

    /// <summary>
    /// Executes a read command against a healthy read replica (or falls back to Primary if configured).
    /// </summary>
    Task<INpOnWrapperResult?> ExecuteReadAsync(IBaseNpOnDbCommand dbCommand);

    /// <summary>
    /// Executes a <see cref="NpOnDbExecuteCommand"/> against a healthy read replica.
    /// </summary>
    Task<INpOnWrapperResult?> ExecuteReadAsync(NpOnDbExecuteCommand executeCommand);

    /// <summary>
    /// Executes a typed read query against a healthy read replica using Dynamic IL Emit object mapping.
    /// </summary>
    Task<List<T>> QueryReadAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class;

    /// <summary>
    /// Executes a parameterized SQL/CQL read query against a healthy read replica using Dynamic IL Emit object mapping.
    /// </summary>
    Task<List<T>> QueryReadAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class;

    /// <summary>
    /// Returns the live health and active-load snapshot of all configured read-replica slots.
    /// </summary>
    ReplicaSlotHealthSnapshot[] GetReplicaHealthSnapshot();
}
