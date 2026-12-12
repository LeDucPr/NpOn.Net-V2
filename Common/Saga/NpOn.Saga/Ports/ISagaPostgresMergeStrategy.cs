using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Represents a queued domain mutation batch inside a <see cref="SagaTransactionBuilder"/> transaction plan.
/// </summary>
public sealed record SagaDomainBatchOp(
    IReadOnlyList<BaseDomain> Domains,
    ERepositoryAction Action,
    bool IsUseDefaultWhenNull,
    bool UseMergeReturningCte,
    IReadOnlyList<BaseDomain>? PreSnapshots = null);

/// <summary>
/// Immutable execution plan built by <see cref="SagaTransactionBuilder"/> for provider merge strategies.
/// </summary>
public sealed record SagaTransactionExecutionPlan
{
    public required IBulkCapableFactoryWrapper Repository { get; init; }
    public required ISagaRuntimeContext RuntimeContext { get; init; }
    public required string ActorId { get; init; }
    public required IReadOnlyList<string> AdvisoryLockKeys { get; init; }
    public required IReadOnlyDictionary<Type, IReadOnlyDictionary<Guid, long>> TrackedVersions { get; init; }
    public required IReadOnlyList<SagaDomainBatchOp> DomainOps { get; init; }
    public required IReadOnlyList<SagaOccGuardDescriptor> ExplicitGuards { get; init; }
    public required IReadOnlyList<SagaOutboxEvent> ExplicitOutboxEvents { get; init; }
    public CompiledSagaMetadata? PrimaryMeta { get; init; }
    public BaseDomain? PrimaryDomain { get; init; }
    public ERepositoryAction PrimaryAction { get; init; }
    public string? PrimaryEntityKeyOverride { get; init; }
    public bool EmitOutbox { get; init; }
    public bool EmitAudit { get; init; }
    public required string ResolvedPrimaryEntityKey { get; init; }
}

/// <summary>
/// Strategy port allowing <c>NpOn.Saga.Postgres</c> to execute full PostgreSQL CTE merge,
/// advisory locking, and transaction-scoped outbox commits without coupling <c>NpOn.Saga</c> core to <c>Npgsql</c>.
/// </summary>
public interface ISagaPostgresMergeStrategy
{
    /// <summary>
    /// Returns <see langword="true"/> if this strategy handles <paramref name="repository"/>.
    /// </summary>
    bool CanHandle(IBulkCapableFactoryWrapper repository);

    /// <summary>
    /// Commits the Saga execution plan atomically against PostgreSQL.
    /// </summary>
    Task<SagaCommitResult> CommitAsync(
        SagaTransactionExecutionPlan plan,
        CancellationToken cancellationToken = default);
}
