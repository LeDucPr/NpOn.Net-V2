using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Typed <see cref="IPostgresFactoryWrapper"/> fluent repository extensions for <c>NpOn.Saga</c>.
/// </summary>
public static class PostgresSagaRepositoryExtensions
{
    public static SagaTransactionBuilder WithSaga(
        this IPostgresFactoryWrapper repository,
        Guid? actorId = null,
        ISagaRuntimeAccessor? runtimeAccessor = null)
        => SagaRepositoryExtensions.WithSaga((IBulkCapableFactoryWrapper)repository, actorId, runtimeAccessor);

    public static SagaTransactionBuilder WithSaga(
        this IPostgresFactoryWrapper repository,
        string? actorId,
        ISagaRuntimeAccessor? runtimeAccessor = null)
        => SagaRepositoryExtensions.WithSaga((IBulkCapableFactoryWrapper)repository, actorId, runtimeAccessor);

    public static SagaTransactionBuilder WithSaga(
        this IPostgresFactoryWrapper repository,
        Guid? actorId,
        SagaOptimisticConcurrencyExecutor? executor,
        SagaAuditChannel? auditChannel = null,
        ILogger? logger = null)
        => SagaRepositoryExtensions.WithSaga((IBulkCapableFactoryWrapper)repository, actorId, executor, auditChannel, logger);

    public static Task<TResponse> WithOccRetryAsync<TResponse>(
        this IPostgresFactoryWrapper repository,
        TResponse response,
        Func<CancellationToken, Task> operation,
        int maxRetries = 3,
        string? conflictMessage = null,
        ISagaRuntimeAccessor? runtimeAccessor = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ICommonOperationResponse
        => SagaRepositoryExtensions.WithOccRetryAsync((IBulkCapableFactoryWrapper)repository, response, operation, maxRetries, conflictMessage, runtimeAccessor, cancellationToken);

    public static Task<bool> WithSagaRetryAsync<TResponse>(
        this IPostgresFactoryWrapper repository,
        TResponse response,
        Func<Task> operation,
        int maxRetries = 3,
        string? conflictMessage = null,
        ISagaRuntimeAccessor? runtimeAccessor = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ICommonOperationResponse
        => SagaRepositoryExtensions.WithSagaRetryAsync((IBulkCapableFactoryWrapper)repository, response, operation, maxRetries, conflictMessage, runtimeAccessor, cancellationToken);

    /// <summary>
    /// Explicitly commits a <see cref="SagaTransactionBuilder"/> using PostgreSQL's native CTE / advisory-lock strategy
    /// even when DI did not register <see cref="ISagaPostgresMergeStrategy"/> on the ambient context.
    /// </summary>
    public static async Task<SagaCommitResult> CommitPostgresAsync(
        this SagaTransactionBuilder builder,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var plan = await builder.PrepareExecutionPlanAsync(ct).ConfigureAwait(false);
        if (plan.Repository is not IPostgresFactoryWrapper pgRepository)
        {
            throw new NotSupportedException(
                $"Repository '{plan.Repository.GetType().Name}' does not implement IPostgresFactoryWrapper.");
        }

        return await PostgresSagaMergeStrategy.CommitPostgresCoreAsync(plan, pgRepository, ct).ConfigureAwait(false);
    }
}
