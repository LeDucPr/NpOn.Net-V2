using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Extensions.NpOn.Saga.Reconciliation;

/// <summary>
/// Engine-specific snapshot query dialect provider for <see cref="MultiEngineReconciler"/>.
/// Implemented by provider packages such as <c>NpOn.Saga.ClickHouse</c> without coupling <c>NpOn.Saga</c> core to concrete factory wrappers.
/// </summary>
public interface ISagaSnapshotDialectProvider
{
    /// <summary>
    /// Gets the database engine handled by this dialect provider.
    /// </summary>
    EDb Engine { get; }

    /// <summary>
    /// Builds the engine-specific snapshot query command for <paramref name="config"/>.
    /// </summary>
    IBaseNpOnDbCommand BuildSnapshotCommand(EngineSnapshotConfig config);
}
