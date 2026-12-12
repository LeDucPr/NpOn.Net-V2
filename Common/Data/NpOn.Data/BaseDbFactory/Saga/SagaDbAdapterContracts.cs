using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Extensions.NpOn.BaseDbFactory.Saga;

/// <summary>
/// Describes the Saga, OCC, advisory locking, and transactional capabilities of a UDAL database engine.
/// Provides explicit Fail-Fast guards so unsupported ACID/OCC operations never silently degrade.
/// </summary>
public sealed record SagaEngineCapabilities
{
    public required EDb Engine { get; init; }
    public bool SupportsAcidOcc { get; init; }
    public bool SupportsReturningDelta { get; init; }
    public bool SupportsMultiDocAcidTransactions { get; init; }
    public bool SupportsAdvisoryLocks { get; init; }
    public bool SupportsTransactionalOutbox { get; init; }
    public ESagaMergeSemantics MergeSemantics { get; init; } = ESagaMergeSemantics.Unsupported;
    public string DiagnosticReason { get; init; } = string.Empty;

    public void EnsureAcidOccSupported(string? operation = null)
    {
        if (!SupportsAcidOcc)
        {
            string opSuffix = string.IsNullOrWhiteSpace(operation) ? string.Empty : $" for '{operation}'";
            string detail = string.IsNullOrWhiteSpace(DiagnosticReason)
                ? "Engine does not support atomic Optimistic Concurrency Control (OCC)."
                : DiagnosticReason;
            throw new NotSupportedException(
                $"Engine '{Engine}' (MergeSemantics={MergeSemantics}) does not support ACID OCC{opSuffix}. {detail}");
        }
    }

    public void EnsureMultiDocAcidSupported(string? operation = null)
    {
        if (!SupportsMultiDocAcidTransactions)
        {
            string opSuffix = string.IsNullOrWhiteSpace(operation) ? string.Empty : $" for '{operation}'";
            string detail = string.IsNullOrWhiteSpace(DiagnosticReason)
                ? "Engine does not support multi-statement / multi-document ACID transactions."
                : DiagnosticReason;
            throw new NotSupportedException(
                $"Engine '{Engine}' (MergeSemantics={MergeSemantics}) does not support multi-document ACID transactions{opSuffix}. {detail}");
        }
    }

    public void EnsureAdvisoryLockSupported(string? operation = null)
    {
        if (!SupportsAdvisoryLocks)
        {
            string opSuffix = string.IsNullOrWhiteSpace(operation) ? string.Empty : $" for '{operation}'";
            string detail = string.IsNullOrWhiteSpace(DiagnosticReason)
                ? "Engine does not support session/transaction advisory locks."
                : DiagnosticReason;
            throw new NotSupportedException(
                $"Engine '{Engine}' (MergeSemantics={MergeSemantics}) does not support advisory locks{opSuffix}. {detail}");
        }
    }

    public void EnsureTransactionalOutboxSupported(string? operation = null)
    {
        if (!SupportsTransactionalOutbox)
        {
            string opSuffix = string.IsNullOrWhiteSpace(operation) ? string.Empty : $" for '{operation}'";
            string detail = string.IsNullOrWhiteSpace(DiagnosticReason)
                ? "Engine does not support atomic Transactional Outbox writes."
                : DiagnosticReason;
            throw new NotSupportedException(
                $"Engine '{Engine}' (MergeSemantics={MergeSemantics}) does not support Transactional Outbox{opSuffix}. {detail}");
        }
    }
}

public readonly record struct SagaMergeDeltaField(
    string ColumnName,
    object? OldValue,
    object? NewValue,
    ESagaMaskMode MaskMode);

public sealed record SagaMergeAuditRecord(
    string EntityType,
    string EntityKey,
    EMergeClassification Classification,
    long FromVersion,
    long ToVersion,
    IReadOnlyList<SagaMergeDeltaField> Deltas,
    string? ChangedFieldsJson,
    bool OutboxWritten);

public sealed record SagaMergeBatchResult
{
    public int InsertedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int NoOpCount { get; init; }
    public int ConflictCount { get; init; }
    public int OutboxInsertedCount { get; init; }
    public IReadOnlyList<SagaMergeAuditRecord> AuditRecords { get; init; } = [];
}

public sealed record SagaMergeColumnSpec(
    string ColumnName,
    Type MemberType,
    bool IsPrimaryKey,
    bool IsVersion,
    bool IsIgnored,
    ESagaMaskMode MaskMode,
    ESagaMergeRule MergeRule);

public sealed record SagaMergeEntityRequest(
    string EntityKey,
    long KeyHash,
    Guid SagaId,
    object PrimaryKeyValue,
    long? ExpectedVersion,
    object?[] ColumnValues);

public sealed record SagaOutboxExplicitItem(
    Guid SagaId,
    string EntityType,
    string EntityKey,
    long KeyHash,
    long PreVersion,
    long PostVersion,
    long SequenceNumber,
    string EventType,
    string PayloadJson);

public sealed record SagaMergeExecutionRequest
{
    public required string TableName { get; init; }
    public required string QualifiedTableName { get; init; }
    public required string PrimaryKeyColumn { get; init; }
    public required string VersionColumn { get; init; }
    public bool HasNumericVersion { get; init; }
    public bool UseOcc { get; init; }
    public bool EmitOutbox { get; init; }
    public bool IsUseDefaultWhenNull { get; init; }
    public string ActorId { get; init; } = "system";
    public string? OutboxEventPrefix { get; init; }
    public string LastSagaIdColumn { get; init; } = "last_saga_id";
    public IReadOnlyList<string> LockKeys { get; init; } = [];
    public required IReadOnlyList<SagaMergeColumnSpec> Columns { get; init; }
    public required IReadOnlyList<SagaMergeEntityRequest> Entities { get; init; }
    public IReadOnlyList<SagaOutboxExplicitItem> ExplicitOutboxItems { get; init; } = [];
}

/// <summary>
/// Engine-neutral OCC conflict exception thrown by <see cref="ISagaDbAdapter"/> implementations
/// and mapped to <c>SagaConcurrencyConflictException</c> inside <c>NpOn.Saga</c>.
/// </summary>
public sealed class SagaAdapterConflictException : Exception, IHasErrorCode
{
    public EErrorCode ErrorCode => EErrorCode.ConcurrencyConflict;
    public string EntityTypeName { get; }
    public string EntityKey { get; }
    public long ExpectedVersion { get; }
    public long? ActualVersion { get; }
    public Guid? ExpectedVersionUuid { get; }

    public SagaAdapterConflictException(
        string entityTypeName,
        string entityKey,
        long expectedVersion,
        long? actualVersion = null,
        Exception? innerException = null)
        : base(
            actualVersion.HasValue
                ? $"OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version {expectedVersion}, actual {actualVersion.Value}."
                : $"OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version was {expectedVersion}.",
            innerException)
    {
        EntityTypeName = string.IsNullOrWhiteSpace(entityTypeName) ? "unknown" : entityTypeName;
        EntityKey = entityKey ?? string.Empty;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }

    public SagaAdapterConflictException(
        string entityTypeName,
        string entityKey,
        Guid expectedVersionUuid,
        Exception? innerException = null)
        : base(
            $"UUID OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version_id was {expectedVersionUuid}.",
            innerException)
    {
        EntityTypeName = string.IsNullOrWhiteSpace(entityTypeName) ? "unknown" : entityTypeName;
        EntityKey = entityKey ?? string.Empty;
        ExpectedVersion = 0;
        ExpectedVersionUuid = expectedVersionUuid;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }
}

/// <summary>
/// Unified Saga/OCC/Merge capability adapter implemented by UDAL database factory wrappers.
/// </summary>
public interface ISagaDbAdapter
{
    SagaEngineCapabilities SagaCapabilities { get; }

    Task<SagaEngineCapabilities> ResolveCapabilitiesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(SagaCapabilities);

    Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default);

    Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default);

    IBaseNpOnDbCommand? BuildLockCommand(string lockKey);

    Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default);

    Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default)
    {
        SagaCapabilities.EnsureTransactionalOutboxSupported("ExecuteSagaOutboxOnlyAsync");
        throw new NotSupportedException(
            $"Engine '{SagaCapabilities.Engine}' does not implement standalone Transactional Outbox inserts.");
    }

    Task<IReadOnlyList<(string Key, long Version)>?> ReadSnapshotPairsAsync(
        string qualifiedTable,
        string pkColumn,
        string versionColumn,
        string? whereClause = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<(string Key, long Version)>?>(null);
}

/// <summary>
/// Marker/unified contract combining <see cref="IBulkCapableFactoryWrapper"/> and <see cref="ISagaDbAdapter"/>.
/// </summary>
public interface ISagaMergeCapableWrapper : IBulkCapableFactoryWrapper, ISagaDbAdapter
{
}
