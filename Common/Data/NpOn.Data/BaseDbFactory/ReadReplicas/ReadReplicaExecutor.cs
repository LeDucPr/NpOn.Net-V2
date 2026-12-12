using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Dedicated internal read-replica executor leveraging <see cref="BaseDbFactoryWrapper"/> connection acquisition,
/// 1-attempt-per-replica failover across distinct healthy replicas, circuit breaking, and strict Primary fallback control.
/// </summary>
public sealed class ReadReplicaExecutor : BaseDbFactoryWrapper, IAsyncDisposable
{
    private const int MaxFailoverReplicas = 3;
    private readonly ReplicaPoolRouter _router;
    private readonly IDbFactoryWrapper _primaryFallback;
    private int _disposed;

    public ReadReplicaExecutor(
        EDb dbType,
        ReplicaPoolRouter router,
        IDbFactoryWrapper primaryFallback,
        ILogger? logger = null) : base(logger)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(primaryFallback);

        DbType = dbType;
        _router = router;
        _primaryFallback = primaryFallback;
    }

    public ReplicaPoolRouter Router => _router;

    /// <summary>
    /// Executes a read command across healthy replicas, falling back to Primary only when configured
    /// and throwing explicitly when all replicas are unavailable and <see cref="ReplicaPoolRouter.FallbackToPrimaryOnFailure"/> is <c>false</c>.
    /// </summary>
    public Task<INpOnWrapperResult?> ExecuteOnReplicaAsync(IBaseNpOnDbCommand dbCommand)
    {
        if (_router.ReplicaCount == 0)
            return _primaryFallback.ExecuteAsync(dbCommand);

        return ExecuteWithReplicaFailoverAsync(
            connection => connection.Driver.Execute(dbCommand),
            () => _primaryFallback.ExecuteAsync(dbCommand));
    }

    /// <summary>
    /// Executes a typed read query across healthy replicas, honoring <see cref="ReplicaPoolRouter.FallbackToPrimaryOnFailure"/>.
    /// </summary>
    public async Task<List<T>> QueryOnReplicaAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class
    {
        if (_router.ReplicaCount == 0)
            return await _primaryFallback.QueryAsync<T>(dbCommand).ConfigureAwait(false);

        return await ExecuteWithReplicaFailoverAsync(
            connection => connection.Driver.QueryAsync<T>(dbCommand),
            async () => (List<T>?)await _primaryFallback.QueryAsync<T>(dbCommand).ConfigureAwait(false)).ConfigureAwait(false)
               ?? new List<T>(0);
    }

    private async Task<TResult?> ExecuteWithReplicaFailoverAsync<TResult>(
        Func<NpOnDbConnection, Task<TResult>> action,
        Func<Task<TResult?>> primaryFallbackAction) where TResult : class
    {
        ulong triedMask = 0UL;
        int maxReplicaAttempts = Math.Max(1, Math.Min(_router.ReplicaCount, MaxFailoverReplicas));
        Exception? lastException = null;
        TResult? lastFailedResult = null;

        for (int attempt = 1; attempt <= maxReplicaAttempts; attempt++)
        {
            IDbDriverFactory? currentFactory = _router.SelectReplicaFactory(
                EDbAccessMode.Read, triedMask, out int enteredSlot);

            if (currentFactory == null || enteredSlot < 0)
                break;

            if (enteredSlot < 64)
                triedMask |= 1UL << enteredSlot;

            _router.EnterSlot(enteredSlot);
            try
            {
                // 1 execution attempt per replica to avoid 3x3 retry amplification before failing over.
                TResult? result = await ExecuteOnSpecificFactoryAsync(
                    currentFactory,
                    action,
                    isReadOnlyOrIdempotent: true,
                    maxExecutionAttempts: 1).ConfigureAwait(false);

                if (result is INpOnWrapperResult wrapperResult && !wrapperResult.Status && IsReplicaTransportError(wrapperResult))
                {
                    _router.RecordFailure(enteredSlot);
                    lastFailedResult = result;
                    lastException = wrapperResult.LastException;
                    continue;
                }

                _router.RecordSuccess(enteredSlot);
                return result;
            }
            catch (Exception ex) when (IsReplicaFailoverException(ex) || ex is ObjectDisposedException)
            {
                _router.RecordFailure(enteredSlot);
                lastException = ex;
            }
            finally
            {
                // Always decrement the exact slot that was entered on this iteration.
                _router.ExitSlot(enteredSlot);
            }
        }

        if (_router.FallbackToPrimaryOnFailure)
        {
            return await primaryFallbackAction().ConfigureAwait(false);
        }

        if (lastException != null)
            throw lastException;

        if (lastFailedResult != null)
            return lastFailedResult;

        throw new InvalidOperationException(
            $"All {_router.ReplicaCount} read replica(s) for '{DbType}' are unavailable or disposed and FallbackToPrimaryOnFailure is disabled.");
    }

    private static bool IsReplicaTransportError(INpOnWrapperResult result)
        => result.LastException != null && IsReplicaFailoverException(result.LastException);

    private static bool IsReplicaFailoverException(Exception ex)
        => IsConnectionDropOrTransientException(ex, isValidSession: false);

    public new ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return ValueTask.CompletedTask;

        return _router.DisposeAsync();
    }
}
