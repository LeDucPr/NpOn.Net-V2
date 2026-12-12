using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// PostgreSQL implementation of <see cref="ISagaPostgresMergeStrategy"/> executing atomic
/// advisory locks, OCC guards, <see cref="SagaPostgresMergeExecutor"/> CTEs, and transactional outbox inserts.
/// </summary>
public sealed class PostgresSagaMergeStrategy : ISagaPostgresMergeStrategy
{
    public bool CanHandle(IBulkCapableFactoryWrapper repository) =>
        repository is IPostgresFactoryWrapper;

    public async Task<SagaCommitResult> CommitAsync(
        SagaTransactionExecutionPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Repository is not IPostgresFactoryWrapper pgRepository)
        {
            throw new NotSupportedException(
                $"Repository '{plan.Repository.GetType().Name}' does not implement IPostgresFactoryWrapper.");
        }

        return await CommitPostgresCoreAsync(plan, pgRepository, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<SagaCommitResult> CommitPostgresCoreAsync(
        SagaTransactionExecutionPlan plan,
        IPostgresFactoryWrapper pgRepository,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(pgRepository);
        ct.ThrowIfCancellationRequested();

        var commands = new List<IBaseNpOnDbCommand>();
        var occGuards = new List<SagaOccGuardDescriptor>();
        var mergeReturningBatches = new List<SagaPostgresMergeCommandBatch>();

        // 1. Canonical 64-bit pg_advisory_xact_lock ordered by (Hash64(key), key) to eliminate 40P01 deadlocks
        foreach (string lockKey in plan.AdvisoryLockKeys
                     .OrderBy(static k => SagaKeyHasher.Hash64(k.AsSpan()))
                     .ThenBy(static k => k, StringComparer.Ordinal))
        {
            commands.Add(PostgresSagaOccExtensions.BuildAdvisoryLockCommand(lockKey));
        }

        // 2. Determine which tracked BigInt OCC guards are NOT already handled by a MergeReturning CTE
        var mergeReturningDomainTypes = new HashSet<Type>();
        foreach (var op in plan.DomainOps)
        {
            if (op.UseMergeReturningCte && op.Domains.Count > 0)
                mergeReturningDomainTypes.Add(op.Domains[0].GetType());
        }

        long primaryPreVer = 0;
        long primaryPostVer = 1;
        bool primaryVersionCaptured = false;

        foreach (var typeEntry in plan.TrackedVersions.OrderBy(static kvp => CompiledSagaMetadata.Resolve(kvp.Key).TableName, StringComparer.Ordinal))
        {
            var meta = CompiledSagaMetadata.Resolve(typeEntry.Key);
            if (!meta.AutoOcc || meta.IsUuidVersion || !meta.HasVersionMember)
                continue;

            bool handledByMergeCte = mergeReturningDomainTypes.Contains(typeEntry.Key);
            bool isPrimaryType = plan.PrimaryMeta != null && plan.PrimaryMeta.DomainType == typeEntry.Key;

            foreach (var pkEntry in typeEntry.Value.OrderBy(static k => k.Key))
            {
                if (!handledByMergeCte)
                {
                    var guard = PostgresSagaOccExtensions.BuildVersionBumpGuardByMeta(meta, pkEntry.Key, pkEntry.Value);
                    occGuards.Add(guard);
                    commands.Add(guard.Command);
                }

                if (isPrimaryType || !primaryVersionCaptured)
                {
                    primaryPreVer = pkEntry.Value;
                    primaryPostVer = pkEntry.Value + 1;
                    if (isPrimaryType)
                        primaryVersionCaptured = true;
                }
            }
        }

        foreach (var guard in plan.ExplicitGuards)
        {
            occGuards.Add(guard);
            commands.Add(guard.Command);
        }

        // 3. Domain operations (either MergeReturning CTE or standard CommandBuilder)
        bool hasExplicitOutbox = plan.ExplicitOutboxEvents.Count > 0;
        var ramDeltaAudits = new List<SagaEntityAudit>();

        foreach (var op in plan.DomainOps)
        {
            if (op.Domains.Count == 0)
                continue;

            var meta = CompiledSagaMetadata.Resolve(op.Domains[0].GetType());
            if (op.UseMergeReturningCte)
            {
                plan.TrackedVersions.TryGetValue(meta.DomainType, out var expMap);
                bool emitCteOutbox = plan.EmitOutbox && !hasExplicitOutbox && meta.EmitOutboxByDefault;
                var mergeBatch = SagaPostgresMergeExecutor.BuildMergeReturningBatch(
                    meta,
                    op.Domains,
                    expMap,
                    op.IsUseDefaultWhenNull,
                    useOcc: meta.AutoOcc && meta.HasVersionMember,
                    emitOutbox: emitCteOutbox,
                    actorId: plan.ActorId);

                mergeReturningBatches.Add(mergeBatch);
                commands.Add(mergeBatch.Command);
                occGuards.AddRange(mergeBatch.Guards);
            }
            else
            {
                commands.Add(pgRepository.CommandBuilder(op.Domains, op.Action, op.IsUseDefaultWhenNull));

                if (plan.EmitAudit && meta.EmitAuditByDefault)
                {
                    SagaTransactionBuilder.PrepareRamAuditsForOp(
                        meta,
                        op,
                        primaryPreVer,
                        primaryPostVer,
                        plan.ActorId,
                        plan.RuntimeContext.FieldPlugins,
                        ramDeltaAudits);
                }
            }
        }

        // 4. Outbox inserts
        int outboxInsertedCount = 0;

        if (plan.EmitOutbox)
        {
            if (hasExplicitOutbox)
            {
                for (int i = 0; i < plan.ExplicitOutboxEvents.Count; i++)
                {
                    var evt = plan.ExplicitOutboxEvents[i];
                    commands.Add(PostgresSagaOccExtensions.BuildOutboxInsertCommand(
                        evt, evt.PreVersion, evt.PostVersion));
                    outboxInsertedCount++;
                }
            }
            else if (plan.PrimaryMeta != null && plan.PrimaryMeta.EmitOutboxByDefault && mergeReturningBatches.Count == 0)
            {
                string entityKey = plan.ResolvedPrimaryEntityKey;
                string prefix = !string.IsNullOrWhiteSpace(plan.PrimaryMeta.OutboxEventPrefix)
                    ? plan.PrimaryMeta.OutboxEventPrefix!
                    : plan.PrimaryMeta.TableName;
                string eventType = $"{prefix}:{plan.PrimaryAction}";
                string payloadJson = plan.PrimaryDomain != null
                    ? plan.PrimaryMeta.ExtractSnapshotJson(plan.PrimaryDomain, plan.RuntimeContext.FieldPlugins)
                    : JsonMode.ToJson(new { entity_key = entityKey, action = plan.PrimaryAction.ToString() });

                var autoOutbox = new SagaOutboxEvent
                {
                    EntityType = plan.PrimaryMeta.TableName,
                    EntityKey = entityKey,
                    EventType = eventType,
                    PayloadJson = payloadJson,
                    PreVersion = primaryPreVer,
                    PostVersion = primaryPostVer
                };

                commands.Add(PostgresSagaOccExtensions.BuildOutboxInsertCommand(
                    autoOutbox, primaryPreVer, primaryPostVer));
                outboxInsertedCount++;
            }
        }

        if (commands.Count == 0)
            return new SagaCommitResult { Succeeded = true };

        // 5. Execute atomically in a single PostgreSQL transaction
        Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult> results;
        try
        {
            results = await plan.RuntimeContext.Executor.ExecuteTransactionWithOccGuardsAsync(
                pgRepository,
                commands,
                occGuards,
                ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (mergeReturningBatches.Count > 0)
        {
            await SagaPostgresMergeExecutor.ThrowIfOccMismatchAsync(pgRepository, occGuards).ConfigureAwait(false);
            throw;
        }

        // 6. Materialize MergeReturning outcomes and enqueue Delta Audits after ACID commit
        int insertedCount = 0;
        int updatedCount = 0;
        int noOpCount = 0;
        int auditEnqueuedCount = 0;
        var allOutcomes = new List<SagaMergeRowOutcome>();
        var auditChannel = plan.RuntimeContext.AuditChannel;

        try
        {
            foreach (var mergeBatch in mergeReturningBatches)
            {
                if (results.TryGetValue(mergeBatch.Command, out var wrapper) && wrapper.Status)
                {
                    var outcomes = SagaPostgresMergeExecutor.MaterializeOutcomes(
                        mergeBatch, wrapper, plan.RuntimeContext.FieldPlugins);
                    for (int i = 0; i < outcomes.Count; i++)
                    {
                        var o = outcomes[i];
                        allOutcomes.Add(o);
                        switch (o.Classification)
                        {
                            case EMergeClassification.Inserted:
                                insertedCount++;
                                if (o.OutboxWritten) outboxInsertedCount++;
                                break;
                            case EMergeClassification.Updated:
                                updatedCount++;
                                if (o.OutboxWritten) outboxInsertedCount++;
                                break;
                            case EMergeClassification.NoOp:
                                noOpCount++;
                                break;
                        }
                    }

                    if (plan.EmitAudit && mergeBatch.Metadata.EmitAuditByDefault)
                    {
                        SagaPostgresMergeExecutor.EnqueueAudits(auditChannel, outcomes, plan.ActorId);
                        auditEnqueuedCount += outcomes.Count(static o => o.Classification != EMergeClassification.NoOp);
                    }
                }
            }
        }
        finally
        {
            foreach (var res in results.Values)
            {
                res?.Dispose();
            }
        }

        if (plan.EmitAudit && auditChannel != null && ramDeltaAudits.Count > 0)
        {
            for (int i = 0; i < ramDeltaAudits.Count; i++)
            {
                if (SagaOptimisticConcurrencyExecutor.TryEnqueueAudit(auditChannel, ramDeltaAudits[i]))
                {
                    auditEnqueuedCount++;
                }
            }
        }

        return new SagaCommitResult
        {
            Succeeded = true,
            InsertedCount = insertedCount,
            UpdatedCount = updatedCount,
            NoOpCount = noOpCount,
            OutboxInsertedCount = outboxInsertedCount,
            AuditEnqueuedCount = auditEnqueuedCount,
            MergeOutcomes = allOutcomes
        };
    }
}
