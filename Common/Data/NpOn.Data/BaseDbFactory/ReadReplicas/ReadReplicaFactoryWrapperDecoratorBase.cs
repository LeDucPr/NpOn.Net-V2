using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Reusable opt-in Decorator base that wraps an existing Primary <see cref="IBulkCapableFactoryWrapper"/>
/// and routes pure read operations (<see cref="EDbAccessMode.Read"/> / <see cref="EQueryAccessMode.Read"/>)
/// across a <see cref="ReadReplicaExecutor"/> while pinning all writes, transactions, bulk operations,
/// Saga OCC/Outbox/Inbox adapters, and unclassified queries strictly to Primary.
/// </summary>
public abstract class ReadReplicaFactoryWrapperDecoratorBase<TPrimary>
    : IBulkCapableFactoryWrapper, IDbReadFactoryWrapper, ISagaMergeCapableWrapper, IActionGenerator, IAsyncDisposable
    where TPrimary : class, IBulkCapableFactoryWrapper
{
    protected readonly TPrimary Primary;
    protected readonly ReadReplicaExecutor ReplicaExecutor;
    private int _disposed;

    protected ReadReplicaFactoryWrapperDecoratorBase(TPrimary primary, ReadReplicaExecutor replicaExecutor)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(replicaExecutor);

        Primary = primary;
        ReplicaExecutor = replicaExecutor;
    }

    public string? FactoryOptionCode => Primary.FactoryOptionCode;

    public EDb GetDbType() => Primary.GetDbType();

    // ── Routed Read/Write Entry Points ───────────────────────────────────────

    public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
    {
        ArgumentNullException.ThrowIfNull(dbCommand);
        return dbCommand.AccessMode == EDbAccessMode.Read
            ? ReplicaExecutor.ExecuteOnReplicaAsync(dbCommand)
            : Primary.ExecuteAsync(dbCommand);
    }

    public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class
    {
        ArgumentNullException.ThrowIfNull(dbCommand);
        return dbCommand.AccessMode == EDbAccessMode.Read
            ? ReplicaExecutor.QueryOnReplicaAsync<T>(dbCommand)
            : Primary.QueryAsync<T>(dbCommand);
    }

    public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnExecuteCommand);
        if (npOnExecuteCommand.AccessMode.ToDbAccessMode() == EDbAccessMode.Read)
        {
            IBaseNpOnDbCommand readCmd = BuildCommandFromExecuteCommand(npOnExecuteCommand, EDbAccessMode.Read);
            return ReplicaExecutor.ExecuteOnReplicaAsync(readCmd);
        }

        return Primary.Execute(npOnExecuteCommand);
    }

    // ── Unclassified Raw SQL / Func -> Fail-Safe Primary ─────────────────────

    public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters)
        => Primary.ExecuteAsync(queryString, parameters);

    public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class
        => Primary.QueryAsync<T>(queryString, parameters);

    public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters)
        => Primary.ExecuteFuncParams(funcName, parameters);

    // ── Explicit Compile-Time Read-Only Interface (IDbReadFactoryWrapper) ────

    public Task<INpOnWrapperResult?> ExecuteReadAsync(IBaseNpOnDbCommand dbCommand)
    {
        ArgumentNullException.ThrowIfNull(dbCommand);
        return IsSafeForReplicaRead(dbCommand)
            ? ReplicaExecutor.ExecuteOnReplicaAsync(dbCommand)
            : Primary.ExecuteAsync(dbCommand);
    }

    public Task<INpOnWrapperResult?> ExecuteReadAsync(NpOnDbExecuteCommand executeCommand)
    {
        ArgumentNullException.ThrowIfNull(executeCommand);
        if (executeCommand.AccessMode == EQueryAccessMode.Read)
        {
            IBaseNpOnDbCommand readCmd = BuildCommandFromExecuteCommand(executeCommand, EDbAccessMode.Read);
            return ReplicaExecutor.ExecuteOnReplicaAsync(readCmd);
        }

        // Unspecified / ReadPrimary / Write fail safe to Primary (never route unverified DML or ExecFunc to replicas).
        return Primary.Execute(executeCommand);
    }

    public Task<List<T>> QueryReadAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class
    {
        ArgumentNullException.ThrowIfNull(dbCommand);
        return IsSafeForReplicaRead(dbCommand)
            ? ReplicaExecutor.QueryOnReplicaAsync<T>(dbCommand)
            : Primary.QueryAsync<T>(dbCommand);
    }

    public Task<List<T>> QueryReadAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class
    {
        if (!BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(queryString))
            return Primary.QueryAsync<T>(queryString, parameters);

        var readCmd = new NpOnDbCommand(GetDbType(), queryString, parameters ?? []).WithAccessMode(EDbAccessMode.Read);
        return ReplicaExecutor.QueryOnReplicaAsync<T>(readCmd);
    }

    private static bool IsSafeForReplicaRead(IBaseNpOnDbCommand dbCommand)
    {
        if (dbCommand.AccessMode == EDbAccessMode.Read)
            return true;

        if (dbCommand.AccessMode == EDbAccessMode.Write)
            return false;

        // Unspecified: only allow verified read-only SQL (never raw DML or opaque ExecFunc).
        return dbCommand is INpOnDbCommand sqlCmd
               && BaseDbFactoryWrapper.IsLikelyReadOrIdempotentSql(sqlCmd.CommandText);
    }

    public ReplicaSlotHealthSnapshot[] GetReplicaHealthSnapshot()
        => ReplicaExecutor.Router.GetHealthSnapshot();

    // ── Structurally Primary-Pinned Write / Bulk / Transaction Methods ───────

    public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands)
        => Primary.ExecuteWithTransaction(commands);

    public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.Add(domains, isUseDefaultWhenNull);

    public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.Update(domains, isUseDefaultWhenNull);

    public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.Merge(domains, isUseDefaultWhenNull);

    public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
        => Primary.Delete(domains);

    public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
        => Primary.BulkCopy(table, tableName);

    public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName, CancellationToken cancellationToken)
        => Primary.BulkCopy(table, tableName, cancellationToken);

    public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.BulkCopy(domains, isUseDefaultWhenNull);

    public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.BulkMerge(domains, isUseDefaultWhenNull);

    public IBaseNpOnDbCommand CommandBuilder<T>(
        IEnumerable<T> domains,
        ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
        => Primary.CommandBuilder(domains, actionType, isUseDefaultWhenNull);

    // ── IActionGenerator (Always Primary) ────────────────────────────────────

    public IBaseNpOnDbCommand? TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        if (Primary is IActionGenerator generator)
            return generator.TableActionCommand(table, action, tableName);

        throw new NotSupportedException($"Primary wrapper '{Primary.GetType().Name}' does not implement IActionGenerator.");
    }

    // ── ISagaDbAdapter (Always Primary — OCC, Locks, Outbox, Snapshots) ──────

    private ISagaDbAdapter PrimarySagaAdapter
        => Primary as ISagaDbAdapter
           ?? throw new NotSupportedException($"Primary wrapper '{Primary.GetType().Name}' does not implement ISagaDbAdapter.");

    public SagaEngineCapabilities SagaCapabilities => PrimarySagaAdapter.SagaCapabilities;

    public Task<SagaEngineCapabilities> ResolveCapabilitiesAsync(CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ResolveCapabilitiesAsync(cancellationToken);

    public Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ReadVersionsAsync(qualifiedTable, pkColumn, pkValues, versionColumn, cancellationToken);

    public Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ReadVersionAsync(qualifiedTable, pkColumn, pkValue, versionColumn, cancellationToken);

    public IBaseNpOnDbCommand? BuildLockCommand(string lockKey)
        => PrimarySagaAdapter.BuildLockCommand(lockKey);

    public Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ExecuteSagaMergeAsync(request, cancellationToken);

    public Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ExecuteSagaOutboxOnlyAsync(outboxItems, lockKeys, cancellationToken);

    public Task<IReadOnlyList<(string Key, long Version)>?> ReadSnapshotPairsAsync(
        string qualifiedTable,
        string pkColumn,
        string versionColumn,
        string? whereClause = null,
        CancellationToken cancellationToken = default)
        => PrimarySagaAdapter.ReadSnapshotPairsAsync(qualifiedTable, pkColumn, versionColumn, whereClause, cancellationToken);

    protected IBaseNpOnDbCommand BuildCommandFromExecuteCommand(
        NpOnDbExecuteCommand executeCommand,
        EDbAccessMode accessMode)
    {
        List<INpOnDbCommandParam>? parameters = executeCommand.Parameters?.ToList();
        if (executeCommand.ExecType == EExecType.ExecFunc)
        {
            return new NpOnDbExecFuncCommand(GetDbType(), executeCommand.CommandText, parameters)
                .WithAccessMode(accessMode);
        }

        return new NpOnDbCommand(GetDbType(), executeCommand.CommandText, parameters ?? [])
            .WithAccessMode(accessMode);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await ReplicaExecutor.DisposeAsync().ConfigureAwait(false);
        if (Primary is IAsyncDisposable primaryAsyncDisposable)
        {
            await primaryAsyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (Primary is IDisposable primaryDisposable)
        {
            primaryDisposable.Dispose();
        }
    }
}
