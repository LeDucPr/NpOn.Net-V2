using System.Buffers;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class SagaCommitResult
{
    public bool Succeeded { get; init; }
    public int InsertedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int NoOpCount { get; init; }
    public int OutboxInsertedCount { get; init; }
    public int AuditEnqueuedCount { get; init; }
    public IReadOnlyList<SagaMergeRowOutcome> MergeOutcomes { get; init; } = [];

    public static implicit operator bool(SagaCommitResult? result) => result is { Succeeded: true };
}

public sealed record SagaMergeRowOutcome(
    string EntityType,
    string EntityKey,
    EMergeClassification Classification,
    long FromVersion,
    long ToVersion,
    IReadOnlyList<SagaFieldDelta> Deltas,
    string? ChangedFieldsJson,
    bool OutboxWritten);

/// <summary>
/// Fluent repository extensions on unified <see cref="IBulkCapableFactoryWrapper"/>
/// backed by scoped <see cref="ISagaRuntimeAccessor"/> (<see cref="AsyncLocal{T}"/> fallback).
/// Provider-specific typed overloads (e.g. <c>IPostgresFactoryWrapper</c>) reside in provider packages.
/// </summary>
public static class SagaRepositoryExtensions
{
    public static SagaTransactionBuilder WithSaga(
        this IBulkCapableFactoryWrapper repository,
        Guid? actorId = null,
        ISagaRuntimeAccessor? runtimeAccessor = null)
    {
        string resolvedActor = actorId.HasValue && actorId.Value != Guid.Empty
            ? actorId.Value.ToString("D")
            : "system";
        return new SagaTransactionBuilder(repository, resolvedActor, runtimeAccessor);
    }

    public static SagaTransactionBuilder WithSaga(
        this IBulkCapableFactoryWrapper repository,
        string? actorId,
        ISagaRuntimeAccessor? runtimeAccessor = null)
    {
        string resolvedActor = string.IsNullOrWhiteSpace(actorId) ? "system" : actorId.Trim();
        return new SagaTransactionBuilder(repository, resolvedActor, runtimeAccessor);
    }

    public static SagaTransactionBuilder WithSaga(
        this IBulkCapableFactoryWrapper repository,
        Guid? actorId,
        SagaOptimisticConcurrencyExecutor? executor,
        SagaAuditChannel? auditChannel = null,
        ILogger? logger = null)
    {
        string resolvedActor = actorId.HasValue && actorId.Value != Guid.Empty
            ? actorId.Value.ToString("D")
            : "system";
        var ctx = new SagaRuntimeContext(executor, auditChannel);
        return new SagaTransactionBuilder(repository, resolvedActor, new SagaRuntimeAccessor(ctx), logger);
    }

    public static async Task<TResponse> WithOccRetryAsync<TResponse>(
        this IBulkCapableFactoryWrapper repository,
        TResponse response,
        Func<CancellationToken, Task> operation,
        int maxRetries = 3,
        string? conflictMessage = null,
        ISagaRuntimeAccessor? runtimeAccessor = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ICommonOperationResponse
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(operation);

        var ctx = SagaRuntimeAccessor.ResolveCurrent(runtimeAccessor);
        await ctx.Executor.ExecuteWithOccRetryForResponseAsync(
            response,
            () => operation(cancellationToken),
            maxRetries,
            conflictMessage,
            cancellationToken).ConfigureAwait(false);
        return response;
    }

    public static Task<bool> WithSagaRetryAsync<TResponse>(
        this IBulkCapableFactoryWrapper repository,
        TResponse response,
        Func<Task> operation,
        int maxRetries = 3,
        string? conflictMessage = null,
        ISagaRuntimeAccessor? runtimeAccessor = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ICommonOperationResponse
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(response);
        var ctx = SagaRuntimeAccessor.ResolveCurrent(runtimeAccessor);
        return ctx.Executor.ExecuteWithOccRetryForResponseAsync(
            response,
            operation,
            maxRetries,
            conflictMessage,
            cancellationToken);
    }
}

/// <summary>
/// Declarative fluent transaction builder for Saga/OCC persistence, advisory locks,
/// pre/post IL delta extraction, native MERGE/Upsert/LWT/BulkWrite across UDAL engines,
/// Transactional Outbox, and non-blocking Delta Audit.
/// </summary>
public sealed class SagaTransactionBuilder
{
    private readonly IBulkCapableFactoryWrapper _repository;
    private readonly ISagaRuntimeContext _runtimeContext;
    private readonly SagaOptimisticConcurrencyExecutor _executor;
    private readonly SagaAuditChannel? _auditChannel;
    private readonly ILogger? _logger;
    private readonly string _actorId;

    private readonly List<string> _advisoryLockKeys = [];
    private readonly Dictionary<Type, Dictionary<Guid, long>> _trackedVersions = [];
    private readonly Dictionary<Type, HashSet<Guid>> _autoLookupPks = [];
    private readonly List<SagaDomainBatchOp> _domainOps = [];
    private readonly List<SagaOccGuardDescriptor> _explicitGuards = [];
    private readonly List<SagaOutboxEvent> _explicitOutboxEvents = [];

    private CompiledSagaMetadata? _primaryMeta;
    private BaseDomain? _primaryDomain;
    private ERepositoryAction _primaryAction = ERepositoryAction.Merge;
    private string? _primaryEntityKeyOverride;
    private Type? _primaryDomainTypeOverride;
    private bool _emitOutbox = true;
    private bool _emitAudit = true;

    internal SagaTransactionBuilder(
        IBulkCapableFactoryWrapper repository,
        string actorId,
        ISagaRuntimeAccessor? runtimeAccessor,
        ILogger? logger = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _actorId = string.IsNullOrWhiteSpace(actorId) ? "system" : actorId;
        _runtimeContext = SagaRuntimeAccessor.ResolveCurrent(runtimeAccessor);
        _executor = _runtimeContext.Executor;
        _auditChannel = _runtimeContext.AuditChannel;
        _logger = logger ?? _runtimeContext.LoggerFactory?.CreateLogger<SagaTransactionBuilder>();
    }

    public SagaTransactionBuilder WithLock(params string[] lockKeys)
    {
        if (lockKeys == null)
            return this;

        for (int i = 0; i < lockKeys.Length; i++)
        {
            string? key = lockKeys[i];
            if (!string.IsNullOrWhiteSpace(key) && !_advisoryLockKeys.Contains(key, StringComparer.Ordinal))
            {
                _advisoryLockKeys.Add(key);
            }
        }
        return this;
    }

    public async Task<SagaTransactionBuilder> TrackAsync<TDomain>(Guid pkValue, CancellationToken ct = default)
        where TDomain : BaseDomain
    {
        if (pkValue == Guid.Empty)
            return this;

        ct.ThrowIfCancellationRequested();
        if (_repository is not ISagaDbAdapter adapter)
        {
            throw new NotSupportedException(
                $"Repository '{_repository.GetType().Name}' (Engine={_repository.GetDbType()}) does not implement ISagaDbAdapter for TrackAsync.");
        }

        var meta = CompiledSagaMetadata.Resolve<TDomain>();
        long? ver = meta.HasVersionMember
            ? await adapter.ReadVersionAsync(meta.QualifiedTableName, meta.PrimaryKeyColumn, pkValue, meta.VersionColumn, ct).ConfigureAwait(false)
            : null;

        if (ver.HasValue)
        {
            RegisterTrackedVersion(typeof(TDomain), pkValue, ver.Value);
        }
        return this;
    }

    public async Task<SagaTransactionBuilder> TrackAsync<TDomain>(IEnumerable<Guid>? pkValues, CancellationToken ct = default)
        where TDomain : BaseDomain
    {
        if (pkValues == null)
            return this;

        ct.ThrowIfCancellationRequested();
        var validIds = pkValues.Where(x => x != Guid.Empty).Distinct().ToList();
        if (validIds.Count == 0)
            return this;

        if (_repository is not ISagaDbAdapter adapter)
        {
            throw new NotSupportedException(
                $"Repository '{_repository.GetType().Name}' (Engine={_repository.GetDbType()}) does not implement ISagaDbAdapter for TrackAsync.");
        }

        var meta = CompiledSagaMetadata.Resolve<TDomain>();
        var map = meta.HasVersionMember
            ? await adapter.ReadVersionsAsync(meta.QualifiedTableName, meta.PrimaryKeyColumn, validIds, meta.VersionColumn, ct).ConfigureAwait(false)
            : new Dictionary<Guid, long>();

        foreach (var kvp in map)
        {
            RegisterTrackedVersion(typeof(TDomain), kvp.Key, kvp.Value);
        }
        return this;
    }

    public SagaTransactionBuilder TrackVersion<TDomain>(Guid id, long expectedVersion) where TDomain : BaseDomain
    {
        if (id != Guid.Empty)
        {
            RegisterTrackedVersion(typeof(TDomain), id, expectedVersion);
        }
        return this;
    }

    public SagaTransactionBuilder TrackVersions<TDomain>(IEnumerable<TDomain>? domains) where TDomain : BaseDomain
    {
        if (domains == null)
            return this;

        var meta = CompiledSagaMetadata.Resolve<TDomain>();
        foreach (var domain in domains)
        {
            if (domain == null)
                continue;

            if (meta.GetPrimaryKeyValue(domain) is Guid pkGuid && pkGuid != Guid.Empty)
            {
                long? ver = meta.GetBigIntVersion(domain);
                if (ver.HasValue)
                {
                    RegisterTrackedVersion(typeof(TDomain), pkGuid, ver.Value);
                }
            }
        }
        return this;
    }

    public SagaTransactionBuilder TrackVersions<TDomain>(IReadOnlyDictionary<Guid, long>? expectedVersions)
        where TDomain : BaseDomain
    {
        if (expectedVersions == null)
            return this;

        foreach (var kvp in expectedVersions)
        {
            if (kvp.Key != Guid.Empty)
            {
                RegisterTrackedVersion(typeof(TDomain), kvp.Key, kvp.Value);
            }
        }
        return this;
    }

    public SagaTransactionBuilder ForEntity<TDomain>(Guid pkValue) where TDomain : BaseDomain
    {
        _primaryDomainTypeOverride = typeof(TDomain);
        _primaryMeta = CompiledSagaMetadata.Resolve<TDomain>();
        if (pkValue != Guid.Empty)
        {
            _primaryEntityKeyOverride = pkValue.ToString("D");
        }
        return this;
    }

    public SagaTransactionBuilder Merge<TDomain>(TDomain? domain, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domain == null ? this : EnqueueDomains([domain], ERepositoryAction.Merge, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder Merge<TDomain>(IEnumerable<TDomain>? domains, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domains == null ? this : EnqueueDomains(domains, ERepositoryAction.Merge, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder MergeWithDeltaAudit<TDomain>(
        IEnumerable<TDomain>? domains,
        bool isUseDefaultWhenNull = false) where TDomain : BaseDomain =>
        domains == null ? this : EnqueueDomains(domains, ERepositoryAction.Merge, isUseDefaultWhenNull, useMergeReturningCte: true);

    public SagaTransactionBuilder MergeWithDeltaAudit<TDomain>(
        IReadOnlyList<TDomain> preSnapshots,
        IReadOnlyList<TDomain> postDomains,
        bool isUseDefaultWhenNull = false) where TDomain : BaseDomain
    {
        ArgumentNullException.ThrowIfNull(preSnapshots);
        ArgumentNullException.ThrowIfNull(postDomains);

        var postList = new List<BaseDomain>(postDomains.Count);
        var preList = new List<BaseDomain>(preSnapshots.Count);
        for (int i = 0; i < postDomains.Count; i++)
        {
            if (postDomains[i] == null) continue;
            postList.Add(postDomains[i]);
            InspectDomainForSaga(postDomains[i], ERepositoryAction.Merge, useMergeReturningCte: false);
        }

        for (int i = 0; i < preSnapshots.Count; i++)
        {
            if (preSnapshots[i] != null)
                preList.Add(preSnapshots[i]);
        }

        if (postList.Count > 0)
        {
            _domainOps.Add(new SagaDomainBatchOp(postList, ERepositoryAction.Merge, isUseDefaultWhenNull, UseMergeReturningCte: false, PreSnapshots: preList));
        }

        return this;
    }

    public SagaTransactionBuilder Add<TDomain>(TDomain? domain, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domain == null ? this : EnqueueDomains([domain], ERepositoryAction.Add, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder Add<TDomain>(IEnumerable<TDomain>? domains, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domains == null ? this : EnqueueDomains(domains, ERepositoryAction.Add, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder Update<TDomain>(TDomain? domain, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domain == null ? this : EnqueueDomains([domain], ERepositoryAction.Update, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder Update<TDomain>(IEnumerable<TDomain>? domains, bool isUseDefaultWhenNull = false)
        where TDomain : BaseDomain =>
        domains == null ? this : EnqueueDomains(domains, ERepositoryAction.Update, isUseDefaultWhenNull, useMergeReturningCte: false);

    public SagaTransactionBuilder Delete<TDomain>(TDomain? domain)
        where TDomain : BaseDomain =>
        domain == null ? this : EnqueueDomains([domain], ERepositoryAction.Delete, isUseDefaultWhenNull: false, useMergeReturningCte: false);

    public SagaTransactionBuilder Delete<TDomain>(IEnumerable<TDomain>? domains)
        where TDomain : BaseDomain =>
        domains == null ? this : EnqueueDomains(domains, ERepositoryAction.Delete, isUseDefaultWhenNull: false, useMergeReturningCte: false);

    public SagaTransactionBuilder PublishOutboxEvent<TEvent>(
        string entityType,
        string entityKey,
        TEvent @event,
        long preVersion = 0,
        long postVersion = 1,
        long? sequenceNumber = null)
    {
        ArgumentNullException.ThrowIfNull(@event);
        string resolvedEntityType = string.IsNullOrWhiteSpace(entityType) ? "unknown" : entityType.Trim();
        string resolvedEntityKey = entityKey ?? string.Empty;
        string payloadJson = @event is BaseDomain domainEvent
            ? CompiledSagaMetadata.Resolve(domainEvent.GetType()).ExtractSnapshotJson(domainEvent, _runtimeContext.FieldPlugins)
            : JsonMode.ToJson(@event);

        _explicitOutboxEvents.Add(new SagaOutboxEvent
        {
            SagaId = IndexerMode.CreateSagaId(),
            EntityType = resolvedEntityType,
            EntityKey = resolvedEntityKey,
            EventType = typeof(TEvent).Name,
            PayloadJson = payloadJson,
            PreVersion = preVersion,
            PostVersion = postVersion,
            SequenceNumber = sequenceNumber ?? (postVersion > 0 ? postVersion : 1L)
        });

        return this;
    }

    public SagaTransactionBuilder WithoutOutbox()
    {
        _emitOutbox = false;
        return this;
    }

    public SagaTransactionBuilder WithoutAudit()
    {
        _emitAudit = false;
        return this;
    }

    public async Task<SagaCommitResult> CommitAsync(
        ICommonOperationResponse response,
        string? conflictFailMessage = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(response);

        try
        {
            return await CommitOrThrowAsync(ct).ConfigureAwait(false);
        }
        catch (SagaConcurrencyConflictException ex)
        {
            _logger?.LogWarning(
                ex,
                "Saga OCC conflict on '{EntityType}' key '{EntityKey}'.",
                ex.EntityTypeName, ex.EntityKey);
            response.SetFail(
                string.IsNullOrWhiteSpace(conflictFailMessage)
                    ? SagaOptimisticConcurrencyExecutor.DefaultConflictMessage
                    : conflictFailMessage,
                EErrorCode.ConcurrencyConflict);
            return new SagaCommitResult { Succeeded = false };
        }
        catch (NotSupportedException ex)
        {
            _logger?.LogError(ex, "Saga operation rejected by engine capability guard.");
            response.SetFail(ex.Message, EErrorCode.GrpcUnimplemented);
            return new SagaCommitResult { Succeeded = false };
        }
        catch (Exception ex)
        {
            _logger?.LogError(
                ex,
                "Saga transaction failed on '{EntityType}' key '{EntityKey}'.",
                _primaryMeta?.TableName ?? "unknown",
                _primaryEntityKeyOverride ?? (_primaryDomain != null && _primaryMeta != null ? _primaryMeta.GetEntityKeyString(_primaryDomain) : string.Empty));

            response.SetFail(
                string.IsNullOrWhiteSpace(conflictFailMessage) ? "Saga commit failed" : conflictFailMessage,
                EErrorCode.InternalExceptions);
            return new SagaCommitResult { Succeeded = false };
        }
    }

    public async Task<SagaCommitResult> CommitOrThrowAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        long startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        Guid telemetrySagaId = IndexerMode.CreateSagaId();
        var observer = _runtimeContext.TelemetryObserver;
        string? traceId = observer?.CurrentTraceId ?? System.Diagnostics.Activity.Current?.TraceId.ToString();
        string? correlationId = observer?.CurrentCorrelationId ?? traceId;
        string entityType = _primaryMeta?.TableName ?? "saga_transaction";
        string opName = $"Saga{_primaryAction}";
        string entityKey = _primaryEntityKeyOverride
                           ?? (_primaryDomain != null && _primaryMeta != null
                               ? _primaryMeta.GetEntityKeyString(_primaryDomain)
                               : string.Empty);

        try
        {
            SagaEngineCapabilities? resolvedCaps = _repository is ISagaDbAdapter capabilityAdapter
                ? await capabilityAdapter.ResolveCapabilitiesAsync(ct).ConfigureAwait(false)
                : null;

            EnforceEngineCapabilitiesUpfront(resolvedCaps);

            await ResolvePendingAutoLookupsAsync().ConfigureAwait(false);

            SagaCommitResult result;
            if (_runtimeContext.PostgresMergeStrategy is { } pgStrategy && pgStrategy.CanHandle(_repository))
            {
                result = await pgStrategy.CommitAsync(BuildExecutionPlan(), ct).ConfigureAwait(false);
            }
            else if (_repository is ISagaDbAdapter sagaAdapter)
            {
                result = await CommitViaAdapterAsync(sagaAdapter, ct).ConfigureAwait(false);
            }
            else
            {
                throw new NotSupportedException(
                    $"Repository '{_repository.GetType().Name}' (Engine={_repository.GetDbType()}) does not implement ISagaDbAdapter.");
            }

            if (observer != null)
            {
                double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
                observer.Observe(new SagaTelemetryEvent(
                    Stage: ESagaTelemetryStage.CommitSucceeded,
                    EntityType: entityType,
                    CompositeKey: entityKey,
                    OperationName: opName,
                    SagaId: telemetrySagaId,
                    TraceId: traceId,
                    CorrelationId: correlationId,
                    IsSuccess: result.Succeeded,
                    IsWarning: false,
                    DurationMs: elapsedMs,
                    Summary: $"Inserted={result.InsertedCount}; Updated={result.UpdatedCount}; NoOp={result.NoOpCount}; Outbox={result.OutboxInsertedCount}; Audit={result.AuditEnqueuedCount}",
                    AffectedRows: result.InsertedCount + result.UpdatedCount));

                if (result.OutboxInsertedCount > 0)
                {
                    observer.Observe(new SagaTelemetryEvent(
                        Stage: ESagaTelemetryStage.OutboxEnqueued,
                        EntityType: entityType,
                        CompositeKey: entityKey,
                        OperationName: opName,
                        SagaId: telemetrySagaId,
                        TraceId: traceId,
                        CorrelationId: correlationId,
                        IsSuccess: true,
                        IsWarning: false,
                        DurationMs: elapsedMs,
                        Summary: $"OutboxEnqueued={result.OutboxInsertedCount}",
                        AffectedRows: result.OutboxInsertedCount));
                }

                if (result.AuditEnqueuedCount > 0)
                {
                    observer.Observe(new SagaTelemetryEvent(
                        Stage: ESagaTelemetryStage.MergeDeltaAudited,
                        EntityType: entityType,
                        CompositeKey: entityKey,
                        OperationName: opName,
                        SagaId: telemetrySagaId,
                        TraceId: traceId,
                        CorrelationId: correlationId,
                        IsSuccess: true,
                        IsWarning: false,
                        DurationMs: elapsedMs,
                        Summary: $"AuditEnqueued={result.AuditEnqueuedCount}",
                        AffectedRows: result.AuditEnqueuedCount));
                }
            }

            return result;
        }
        catch (SagaConcurrencyConflictException occEx)
        {
            observer?.Observe(new SagaTelemetryEvent(
                Stage: ESagaTelemetryStage.OccConflict,
                EntityType: occEx.EntityTypeName ?? entityType,
                CompositeKey: occEx.EntityKey ?? entityKey,
                OperationName: opName,
                SagaId: telemetrySagaId,
                TraceId: traceId,
                CorrelationId: correlationId,
                IsSuccess: false,
                IsWarning: true,
                DurationMs: System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds,
                ErrorCode: EErrorCode.ConcurrencyConflict.ToString(),
                ErrorMessage: occEx.Message));
            throw;
        }
    }

    public async Task<SagaTransactionExecutionPlan> PrepareExecutionPlanAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await ResolvePendingAutoLookupsAsync().ConfigureAwait(false);
        return BuildExecutionPlan();
    }

    public SagaTransactionExecutionPlan BuildExecutionPlan()
    {
        var trackedReadOnly = new Dictionary<Type, IReadOnlyDictionary<Guid, long>>(_trackedVersions.Count);
        foreach (var kvp in _trackedVersions)
        {
            trackedReadOnly[kvp.Key] = new Dictionary<Guid, long>(kvp.Value);
        }

        return new SagaTransactionExecutionPlan
        {
            Repository = _repository,
            RuntimeContext = _runtimeContext,
            ActorId = _actorId,
            AdvisoryLockKeys = _advisoryLockKeys.ToArray(),
            TrackedVersions = trackedReadOnly,
            DomainOps = _domainOps.ToArray(),
            ExplicitGuards = _explicitGuards.ToArray(),
            ExplicitOutboxEvents = _explicitOutboxEvents.ToArray(),
            PrimaryMeta = _primaryMeta,
            PrimaryDomain = _primaryDomain,
            PrimaryAction = _primaryAction,
            PrimaryEntityKeyOverride = _primaryEntityKeyOverride,
            EmitOutbox = _emitOutbox,
            EmitAudit = _emitAudit,
            ResolvedPrimaryEntityKey = ResolvePrimaryEntityKey()
        };
    }

    public static void PrepareRamAuditsForOp(
        CompiledSagaMetadata meta,
        SagaDomainBatchOp op,
        long primaryPreVer,
        long primaryPostVer,
        string actorId,
        IReadOnlyList<ISagaFieldPlugin>? fieldPlugins,
        List<SagaEntityAudit> targetAudits)
    {
        if (op.PreSnapshots != null)
        {
            int count = Math.Min(op.PreSnapshots.Count, op.Domains.Count);
            var deltaList = new List<SagaFieldDelta>();
            for (int i = 0; i < count; i++)
            {
                deltaList.Clear();
                var pre = op.PreSnapshots[i];
                var post = op.Domains[i];
                meta.ExtractDeltas(pre, post, deltaList);

                if (deltaList.Count == 0)
                    continue;

                string? deltaJson = SagaMaskingHelper.SerializeDeltasJson(
                    deltaList, fieldPlugins, meta.ColumnsByName);
                string key = meta.GetEntityKeyString(post);
                long postVer = meta.GetBigIntVersion(post) ?? primaryPostVer;

                targetAudits.Add(SagaMergeFusionEngine.FuseSingle(
                    meta.TableName,
                    key,
                    isInsert: false,
                    currentVersion: postVer,
                    deltaJson: deltaJson,
                    actorId: actorId));
            }
            return;
        }

        for (int i = 0; i < op.Domains.Count; i++)
        {
            var domain = op.Domains[i];
            string key = meta.GetEntityKeyString(domain);
            string snapJson = meta.ExtractSnapshotJson(domain, fieldPlugins);
            bool isInsert = op.Action == ERepositoryAction.Add || primaryPreVer == 0;
            long curVer = meta.GetBigIntVersion(domain) ?? (isInsert ? 1L : primaryPostVer);

            targetAudits.Add(SagaMergeFusionEngine.FuseSingle(
                meta.TableName,
                key,
                isInsert: isInsert,
                currentVersion: curVer,
                deltaJson: snapJson,
                actorId: actorId));
        }
    }

    private void EnforceEngineCapabilitiesUpfront(SagaEngineCapabilities? resolvedCapabilities = null)
    {
        if (_repository is not ISagaDbAdapter adapter)
            return;

        var caps = resolvedCapabilities ?? adapter.SagaCapabilities;
        string targetName = _primaryMeta?.TableName ?? "saga_operation";

        if (_advisoryLockKeys.Count > 0)
        {
            caps.EnsureAdvisoryLockSupported(targetName);
        }

        bool occRequested = _trackedVersions.Count > 0 || _explicitGuards.Count > 0 ||
            _domainOps.Any(op => op.Domains.Count > 0 &&
                TryResolveMeta(op.Domains[0].GetType(), out var m) &&
                m.AutoOcc && m.HasVersionMember);

        if (occRequested)
        {
            caps.EnsureAcidOccSupported(targetName);
        }

        bool outboxRequested = _emitOutbox && (_explicitOutboxEvents.Count > 0 ||
            _domainOps.Any(op => op.Domains.Count > 0 &&
                TryResolveMeta(op.Domains[0].GetType(), out var m) &&
                m.EmitOutboxByDefault));

        if (outboxRequested && _domainOps.Count > 0)
        {
            caps.EnsureMultiDocAcidSupported($"{targetName} + Transactional Outbox");
        }
        else if (outboxRequested)
        {
            caps.EnsureTransactionalOutboxSupported("saga_outbox");
        }
    }

    private async Task<SagaCommitResult> CommitViaAdapterAsync(
        ISagaDbAdapter adapter,
        CancellationToken ct)
    {
        bool hasExplicitOutbox = _explicitOutboxEvents.Count > 0;
        var explicitOutboxItems = hasExplicitOutbox ? ConvertExplicitOutbox(_explicitOutboxEvents) : Array.Empty<SagaOutboxExplicitItem>();

        if (_domainOps.Count == 0)
        {
            if (!_emitOutbox || explicitOutboxItems.Length == 0)
                return new SagaCommitResult { Succeeded = true };

            try
            {
                int outboxOnlyCount = await adapter.ExecuteSagaOutboxOnlyAsync(
                    explicitOutboxItems, _advisoryLockKeys, ct).ConfigureAwait(false);
                return new SagaCommitResult
                {
                    Succeeded = true,
                    OutboxInsertedCount = outboxOnlyCount
                };
            }
            catch (SagaAdapterConflictException conflictEx)
            {
                throw MapConflictException(conflictEx);
            }
        }

        int totalInserted = 0;
        int totalUpdated = 0;
        int totalNoOp = 0;
        int totalOutbox = 0;
        int totalAudit = 0;
        var allOutcomes = new List<SagaMergeRowOutcome>();

        for (int opIndex = 0; opIndex < _domainOps.Count; opIndex++)
        {
            var op = _domainOps[opIndex];
            if (op.Domains.Count == 0)
                continue;

            var meta = CompiledSagaMetadata.Resolve(op.Domains[0].GetType());
            int colCount = meta.Columns.Count;
            var columnSpecs = new SagaMergeColumnSpec[colCount];
            for (int c = 0; c < colCount; c++)
            {
                var d = meta.Columns[c];
                columnSpecs[c] = new SagaMergeColumnSpec(
                    d.ColumnName, d.MemberType, d.IsPrimaryKey, d.IsVersion, d.IsIgnored, d.MaskMode, d.MergeRule);
            }

            _trackedVersions.TryGetValue(meta.DomainType, out var expMap);
            int rowCount = op.Domains.Count;
            var rentedRows = new object?[rowCount][];
            var entities = new List<SagaMergeEntityRequest>(rowCount);

            try
            {
                for (int r = 0; r < rowCount; r++)
                {
                    var domain = op.Domains[r];
                    var buf = ArrayPool<object?>.Shared.Rent(colCount);
                    rentedRows[r] = buf;
                    meta.ExtractPooledRow(domain, buf);

                    var copyVals = new object?[colCount];
                    Array.Copy(buf, copyVals, colCount);

                    object pkVal = meta.GetPrimaryKeyValue(domain)
                        ?? throw new InvalidOperationException($"Primary key '{meta.PrimaryKeyColumn}' cannot be null on '{meta.DomainType.Name}'.");
                    string entityKey = meta.GetEntityKeyString(domain);
                    long keyHash = SagaKeyHasher.Hash64(entityKey.AsSpan());

                    long? expectedVer = null;
                    if (meta.AutoOcc && meta.HasVersionMember && !meta.IsUuidVersion)
                    {
                        if (pkVal is Guid pkGuid && expMap != null && expMap.TryGetValue(pkGuid, out long tracked))
                            expectedVer = tracked;
                        else
                            expectedVer = meta.GetBigIntVersion(domain);
                    }

                    entities.Add(new SagaMergeEntityRequest(
                        entityKey,
                        keyHash,
                        IndexerMode.CreateSagaId(),
                        pkVal,
                        expectedVer,
                        copyVals));
                }

                bool attachExplicitOutbox = opIndex == 0 && hasExplicitOutbox && _emitOutbox;
                bool emitOutboxForOp = _emitOutbox && (attachExplicitOutbox || (meta.EmitOutboxByDefault && !hasExplicitOutbox));

                var req = new SagaMergeExecutionRequest
                {
                    TableName = meta.TableName,
                    QualifiedTableName = meta.QualifiedTableName,
                    PrimaryKeyColumn = meta.PrimaryKeyColumn,
                    VersionColumn = meta.VersionColumn,
                    HasNumericVersion = meta.HasVersionMember && !meta.IsUuidVersion,
                    UseOcc = meta.AutoOcc && meta.HasVersionMember && !meta.IsUuidVersion,
                    EmitOutbox = emitOutboxForOp,
                    IsUseDefaultWhenNull = op.IsUseDefaultWhenNull,
                    ActorId = _actorId,
                    OutboxEventPrefix = meta.OutboxEventPrefix,
                    LockKeys = opIndex == 0 ? _advisoryLockKeys : Array.Empty<string>(),
                    Columns = columnSpecs,
                    Entities = entities,
                    ExplicitOutboxItems = attachExplicitOutbox ? explicitOutboxItems : Array.Empty<SagaOutboxExplicitItem>()
                };

                SagaMergeBatchResult batchResult;
                try
                {
                    batchResult = await adapter.ExecuteSagaMergeAsync(req, ct).ConfigureAwait(false);
                }
                catch (SagaAdapterConflictException conflictEx)
                {
                    throw MapConflictException(conflictEx);
                }

                totalInserted += batchResult.InsertedCount;
                totalUpdated += batchResult.UpdatedCount;
                totalNoOp += batchResult.NoOpCount;
                totalOutbox += batchResult.OutboxInsertedCount;

                for (int i = 0; i < batchResult.AuditRecords.Count; i++)
                {
                    var ar = batchResult.AuditRecords[i];
                    var fieldDeltas = new SagaFieldDelta[ar.Deltas.Count];
                    for (int d = 0; d < ar.Deltas.Count; d++)
                    {
                        var df = ar.Deltas[d];
                        fieldDeltas[d] = new SagaFieldDelta(df.ColumnName, df.OldValue, df.NewValue, df.MaskMode);
                    }

                    string? serializedJson = (_runtimeContext.FieldPlugins.Count > 0 || string.IsNullOrEmpty(ar.ChangedFieldsJson))
                        ? SagaMaskingHelper.SerializeDeltasJson(fieldDeltas, _runtimeContext.FieldPlugins, meta.ColumnsByName)
                        : ar.ChangedFieldsJson;

                    var outcome = new SagaMergeRowOutcome(
                        ar.EntityType,
                        ar.EntityKey,
                        ar.Classification,
                        ar.FromVersion,
                        ar.ToVersion,
                        fieldDeltas,
                        serializedJson,
                        ar.OutboxWritten);
                    allOutcomes.Add(outcome);

                    if (_emitAudit && meta.EmitAuditByDefault && _auditChannel != null &&
                        ar.Classification != EMergeClassification.NoOp)
                    {
                        Enum.TryParse<ESagaEntityType>(ar.EntityType, ignoreCase: true, out var enumType);
                        var audit = new SagaEntityAudit
                        {
                            SagaId = IndexerMode.CreateSagaId(),
                            EntityType = enumType,
                            EntityTypeName = ar.EntityType,
                            KeyHash = SagaKeyHasher.Hash64(ar.EntityKey.AsSpan()),
                            CompositeKey = ar.EntityKey,
                            OperationType = ar.Classification,
                            FromVersion = ar.FromVersion,
                            ToVersion = ar.ToVersion,
                            ActorId = _actorId,
                            ChangedFieldsJson = serializedJson,
                            CreatedAt = DateTime.UtcNow
                        };
                        if (SagaOptimisticConcurrencyExecutor.TryEnqueueAudit(_auditChannel, audit))
                            totalAudit++;
                    }
                }
            }
            finally
            {
                for (int r = 0; r < rowCount; r++)
                {
                    if (rentedRows[r] != null)
                        ArrayPool<object?>.Shared.Return(rentedRows[r], clearArray: true);
                }
            }
        }

        return new SagaCommitResult
        {
            Succeeded = true,
            InsertedCount = totalInserted,
            UpdatedCount = totalUpdated,
            NoOpCount = totalNoOp,
            OutboxInsertedCount = totalOutbox,
            AuditEnqueuedCount = totalAudit,
            MergeOutcomes = allOutcomes
        };
    }

    private static SagaConcurrencyConflictException MapConflictException(SagaAdapterConflictException ex)
    {
        if (ex.ExpectedVersionUuid.HasValue)
            return new SagaConcurrencyConflictException(ex.EntityTypeName, ex.EntityKey, ex.ExpectedVersionUuid.Value);

        return new SagaConcurrencyConflictException(ex.EntityTypeName, ex.EntityKey, ex.ExpectedVersion, ex.ActualVersion);
    }

    private static SagaOutboxExplicitItem[] ConvertExplicitOutbox(List<SagaOutboxEvent> events)
    {
        var items = new SagaOutboxExplicitItem[events.Count];
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            long keyHash = SagaKeyHasher.Hash64((e.EntityKey ?? string.Empty).AsSpan());
            long seq = e.SequenceNumber ?? (e.PostVersion > 0 ? e.PostVersion : 1L);
            items[i] = new SagaOutboxExplicitItem(
                e.SagaId == Guid.Empty ? IndexerMode.CreateSagaId() : e.SagaId,
                e.EntityType,
                e.EntityKey ?? string.Empty,
                keyHash,
                e.PreVersion,
                e.PostVersion,
                seq,
                e.EventType,
                e.PayloadJson);
        }
        return items;
    }

    private static bool TryResolveMeta(Type domainType, out CompiledSagaMetadata meta)
    {
        try
        {
            meta = CompiledSagaMetadata.Resolve(domainType);
            return true;
        }
        catch
        {
            meta = null!;
            return false;
        }
    }

    private SagaTransactionBuilder EnqueueDomains<TDomain>(
        IEnumerable<TDomain> domains,
        ERepositoryAction action,
        bool isUseDefaultWhenNull,
        bool useMergeReturningCte) where TDomain : BaseDomain
    {
        var list = new List<BaseDomain>();
        foreach (var item in domains)
        {
            if (item == null)
                continue;

            list.Add(item);
            InspectDomainForSaga(item, action, useMergeReturningCte);
        }

        if (list.Count > 0)
        {
            _domainOps.Add(new SagaDomainBatchOp(list, action, isUseDefaultWhenNull, useMergeReturningCte));
        }

        return this;
    }

    private void InspectDomainForSaga(BaseDomain domain, ERepositoryAction action, bool useMergeReturningCte)
    {
        var runtimeType = domain.GetType();
        if (!TryResolveMeta(runtimeType, out var meta))
            return;

        if (!meta.IsSagaEnabled)
            return;

        if (_primaryDomainTypeOverride != null)
        {
            if (_primaryDomainTypeOverride == runtimeType && _primaryDomain == null)
            {
                _primaryMeta = meta;
                _primaryDomain = domain;
                _primaryAction = action;
            }
        }
        else if (_primaryDomain == null)
        {
            _primaryMeta = meta;
            _primaryDomain = domain;
            _primaryAction = action;
        }

        if (!meta.AutoOcc || meta.IsUuidVersion || !meta.HasVersionMember)
            return;

        if (meta.GetPrimaryKeyValue(domain) is not Guid pkGuid || pkGuid == Guid.Empty)
            return;

        long? inlineVersion = meta.GetBigIntVersion(domain);
        if (inlineVersion.HasValue)
        {
            if (!_trackedVersions.TryGetValue(runtimeType, out var alreadyTracked) || !alreadyTracked.ContainsKey(pkGuid))
            {
                RegisterTrackedVersion(runtimeType, pkGuid, inlineVersion.Value);
            }
            return;
        }

        if (action != ERepositoryAction.Add &&
            !useMergeReturningCte &&
            (!_trackedVersions.TryGetValue(runtimeType, out var tracked) || !tracked.ContainsKey(pkGuid)))
        {
            if (!_autoLookupPks.TryGetValue(runtimeType, out var pkSet))
            {
                pkSet = [];
                _autoLookupPks[runtimeType] = pkSet;
            }
            pkSet.Add(pkGuid);
        }
    }

    private void RegisterTrackedVersion(Type domainType, Guid pk, long version)
    {
        if (!_trackedVersions.TryGetValue(domainType, out var map))
        {
            map = [];
            _trackedVersions[domainType] = map;
        }
        map[pk] = version;

        if (_autoLookupPks.TryGetValue(domainType, out var pending))
        {
            pending.Remove(pk);
        }
    }

    private async Task ResolvePendingAutoLookupsAsync()
    {
        if (_autoLookupPks.Count == 0)
            return;

        if (_repository is not ISagaDbAdapter adapter)
            return;

        foreach (var (domainType, pkSet) in _autoLookupPks)
        {
            if (pkSet.Count == 0)
                continue;

            var meta = CompiledSagaMetadata.Resolve(domainType);
            if (!meta.AutoOcc || meta.IsUuidVersion || !meta.HasVersionMember)
                continue;

            var existingVersions = await adapter.ReadVersionsAsync(
                meta.QualifiedTableName,
                meta.PrimaryKeyColumn,
                pkSet,
                meta.VersionColumn).ConfigureAwait(false);

            foreach (var kvp in existingVersions)
            {
                RegisterTrackedVersion(domainType, kvp.Key, kvp.Value);
            }
        }

        _autoLookupPks.Clear();
    }

    private string ResolvePrimaryEntityKey()
    {
        if (!string.IsNullOrWhiteSpace(_primaryEntityKeyOverride))
            return _primaryEntityKeyOverride;

        if (_primaryDomain != null && _primaryMeta != null)
        {
            string key = _primaryMeta.GetEntityKeyString(_primaryDomain);
            if (!string.IsNullOrWhiteSpace(key))
                return key;
        }

        if (_primaryMeta != null && _trackedVersions.TryGetValue(_primaryMeta.DomainType, out var tracked) && tracked.Count > 0)
        {
            return tracked.Keys.First().ToString("D");
        }

        if (_explicitGuards.Count > 0)
            return _explicitGuards[0].EntityKey;

        return IndexerMode.CreateGuid().ToString("D");
    }
}
