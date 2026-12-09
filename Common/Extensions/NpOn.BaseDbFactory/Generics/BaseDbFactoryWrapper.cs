using System.Data.Common;
using System.Net.Sockets;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

public abstract class BaseDbFactoryWrapper : IDbFactoryWrapper
{
    protected IDbDriverFactory? Factory;
    protected EDb DbType;
    private readonly ILogger? _logger;

    // Acquire retry configuration: attempt 1 retries immediately (0 ms) for instant zombie socket recovery;
    // subsequent consecutive failures apply short exponential backoff (25ms -> 50ms -> 100ms -> ... -> 500ms).
    private static readonly TimeSpan InitialAcquireRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan MaxAcquireRetryDelay = TimeSpan.FromMilliseconds(500);
    private const double RetryBackoffMultiplier = 2.0;
    private const int FirstAttempt = 1;
    private const long MinAcquireTimeoutSeconds = 1;
    private const int SingleCharAdvance = 1;
    private const int TwoCharAdvance = 2;

    // Execution retry budget for read-only / idempotent commands when a connection dies mid-flight.
    private const int MaxExecutionRetryAttempts = 3;

    public EDb GetDbType() => DbType;

    protected BaseDbFactoryWrapper(ILogger? logger = null)
    {
        _logger = logger;
    }

    protected BaseDbFactoryWrapper(IDbDriverFactory factory, bool isUseCaching = true, ILogger? logger = null)
    {
        DbType = factory.GetDbType();
        Factory = factory;
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
        _logger = logger;
    }

    public string? FactoryOptionCode => Factory?.DriverOptionKey;

    /// <summary>
    /// Determines whether the leading trimmed SQL/NoSQL keyword of <paramref name="commandText"/> indicates
    /// a read-only or idempotent command that is safe to retry immediately on mid-flight connection drop.
    /// Non-idempotent writes (INSERT/UPDATE/DELETE/MERGE/DROP/ALTER/CREATE/TRUNCATE) return <c>false</c>.
    /// </summary>
    public static bool IsLikelyReadOrIdempotentSql(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return false;
        }

        ReadOnlySpan<char> span = SkipLeadingWhitespaceAndComments(commandText.AsSpan());
        if (span.IsEmpty)
        {
            return false;
        }

        int keywordLength = 0;
        while (keywordLength < span.Length && (char.IsLetterOrDigit(span[keywordLength]) || span[keywordLength] == '_'))
        {
            keywordLength++;
        }

        if (keywordLength == 0)
        {
            return false;
        }

        ReadOnlySpan<char> keyword = span[..keywordLength];
        return keyword.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("WITH", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("SHOW", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("EXPLAIN", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("DESCRIBE", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("DESC", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("PRAGMA", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("MATCH", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("GET", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("PING", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("INFO", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("EXISTS", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("FIND", StringComparison.OrdinalIgnoreCase)
               || keyword.Equals("COUNT", StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> SkipLeadingWhitespaceAndComments(ReadOnlySpan<char> span)
    {
        while (!span.IsEmpty)
        {
            span = span.TrimStart();
            if (span.IsEmpty)
            {
                return span;
            }

            // Single-line SQL comment: -- ... \n
            if (span.Length >= TwoCharAdvance && span[0] == '-' && span[1] == '-')
            {
                int newlineIndex = span.IndexOf('\n');
                if (newlineIndex < 0)
                {
                    return ReadOnlySpan<char>.Empty;
                }

                span = span[(newlineIndex + SingleCharAdvance)..];
                continue;
            }

            // Block SQL comment: /* ... */
            if (span.Length >= TwoCharAdvance && span[0] == '/' && span[1] == '*')
            {
                int endIndex = span[TwoCharAdvance..].IndexOf("*/", StringComparison.Ordinal);
                if (endIndex < 0)
                {
                    return ReadOnlySpan<char>.Empty;
                }

                span = span[(TwoCharAdvance + endIndex + TwoCharAdvance)..];
                continue;
            }

            // Optional leading opening parenthesis, e.g. (SELECT ...)
            if (span[0] == '(')
            {
                span = span[SingleCharAdvance..];
                continue;
            }

            break;
        }

        return span;
    }

    private static bool IsLikelyReadOrIdempotentCommand(IBaseNpOnDbCommand? dbCommand, bool defaultWhenNoCommandText)
    {
        if (dbCommand is INpOnDbCommand sqlCommand)
        {
            return IsLikelyReadOrIdempotentSql(sqlCommand.CommandText);
        }

        if (dbCommand is INpOnDbExecFuncCommand)
        {
            return false;
        }

        return defaultWhenNoCommandText;
    }

    private static bool IsConnectionDropOrTransientException(Exception ex, bool isValidSession)
    {
        if (ex is DbException dbEx)
        {
            return !isValidSession || dbEx.IsTransient;
        }

        if (ex is IOException or SocketException or EndOfStreamException or TimeoutException)
        {
            return true;
        }

        if (ex is InvalidOperationException && !isValidSession)
        {
            return true;
        }

        Exception? inner = ex.InnerException;
        while (inner != null)
        {
            if (inner is IOException or SocketException or EndOfStreamException or TimeoutException)
            {
                return true;
            }

            if (inner is DbException innerDbEx && (!isValidSession || innerDbEx.IsTransient))
            {
                return true;
            }

            inner = inner.InnerException;
        }

        return false;
    }

    /// <summary>
    /// Acquires a connection from the pool, executes an action, and ALWAYS releases the connection asynchronously.
    /// Defaults to read-only/idempotent retry semantics for backward compatibility.
    /// </summary>
    protected Task<TResult?> ExecuteWithConnectionAsync<TResult>(
        Func<NpOnDbConnection, Task<TResult>> action) where TResult : class
        => ExecuteWithConnectionAsync(action, isReadOnlyOrIdempotent: true);

    /// <summary>
    /// Acquires a connection from the pool, executes an action, and ALWAYS releases the connection asynchronously.
    /// Implements fast Gateway Zombie Recovery (0 ms immediate retry on attempt 1) for read-only/idempotent commands
    /// while protecting non-idempotent writes from blind mid-flight retries.
    /// </summary>
    protected async Task<TResult?> ExecuteWithConnectionAsync<TResult>(
        Func<NpOnDbConnection, Task<TResult>> action,
        bool isReadOnlyOrIdempotent) where TResult : class
    {
        var factory = Factory ?? throw new InvalidOperationException("Database Factory has not been initialized.");
        ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);

        for (int attempt = FirstAttempt; attempt <= MaxExecutionRetryAttempts; attempt++)
        {
            var connection = await AcquireConnectionAsync(factory).ConfigureAwait(false);

            try
            {
                return await action(connection).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                bool isSystemLevelFailure = IsConnectionDropOrTransientException(ex, connection.Driver.IsValidSession);
                bool canRetry = isReadOnlyOrIdempotent
                                && isSystemLevelFailure
                                && !factory.IsDisposed
                                && attempt < MaxExecutionRetryAttempts;

                if (!canRetry)
                {
                    _logger?.LogError(ex, isSystemLevelFailure
                        ? (isReadOnlyOrIdempotent
                            ? "BaseDbFactoryWrapper: Connection died mid-execution and retry attempts are exhausted."
                            : "BaseDbFactoryWrapper: Connection died mid-execution during non-idempotent write; skipping blind retry.")
                        : "BaseDbFactoryWrapper: Error executing DB command.");
                    throw;
                }

                // Immediate 0 ms retry on attempt 1 (and subsequent allowed read retries) with a fresh connection.
                _logger?.LogWarning(ex,
                    "BaseDbFactoryWrapper: Connection died mid-execution (attempt {Attempt}/{MaxAttempts}), retrying immediately with a fresh connection...",
                    attempt, MaxExecutionRetryAttempts);
            }
            finally
            {
                await factory.ReleaseConnectionAsync(connection).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("BaseDbFactoryWrapper: Unexpected retry loop exit.");
    }

    /// <summary>
    /// Acquires a connection from the factory using native cancellation waiting (<see cref="CancellationToken"/>).
    /// Retries immediately (0 ms delay) on the first transient failure, then applies short exponential backoff
    /// (25ms -> 50ms -> ... -> 500ms) on subsequent consecutive failures.
    /// </summary>
    private async Task<NpOnDbConnection> AcquireConnectionAsync(IDbDriverFactory factory)
    {
        ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);

        long timeoutSeconds = Math.Max(MinAcquireTimeoutSeconds, factory.ConnectionTimeoutSessions());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var retryDelay = InitialAcquireRetryDelay;
        int attempt = 0;

        while (true)
        {
            ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);
            attempt++;
            try
            {
                var connection = await factory.GetConnectionAsync(cts.Token).ConfigureAwait(false);
                if (connection != null)
                {
                    return connection;
                }
            }
            catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
            {
                ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);
                _logger?.LogWarning(ex, "Timeout while waiting to acquire DbConnection from pool.");
                throw new TimeoutException("Timeout when trying to acquire a DB connection from the pool.", ex);
            }
            catch (Exception ex) when (!factory.IsDisposed
                                       && ex is DbException
                                           or IOException
                                           or SocketException
                                           or EndOfStreamException
                                           or TimeoutException
                                           or InvalidOperationException
                                           or ObjectDisposedException)
            {
                _logger?.LogDebug(ex, "DBConnection acquisition failed on attempt {Attempt}, preparing retry...", attempt);
            }

            ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);

            if (cts.IsCancellationRequested)
            {
                _logger?.LogWarning("Timeout or unable to acquire DbConnection from pool.");
                throw new TimeoutException("Timeout when trying to acquire a DB connection from the pool.");
            }

            // Attempt 1 transient failure: retry immediately (0 ms delay) to recover from zombie/stale gateway sockets.
            if (attempt == FirstAttempt)
            {
                continue;
            }

            try
            {
                await Task.Delay(retryDelay, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
            {
                ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);
                _logger?.LogError(ex, "BaseDbFactoryWrapper: Timeout while backing off for DB connection.");
                throw new TimeoutException("Timeout when trying to acquire a DB connection from the pool.", ex);
            }

            retryDelay = TimeSpan.FromMilliseconds(
                Math.Min(retryDelay.TotalMilliseconds * RetryBackoffMultiplier, MaxAcquireRetryDelay.TotalMilliseconds));
        }
    }

    public async Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
    {
        bool isReadOnlyOrIdempotent = IsLikelyReadOrIdempotentCommand(dbCommand, defaultWhenNoCommandText: false);
        return await ExecuteWithConnectionAsync(
            connection => connection.Driver.Execute(dbCommand),
            isReadOnlyOrIdempotent).ConfigureAwait(false);
    }

    public async Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class
    {
        bool isReadOnlyOrIdempotent = IsLikelyReadOrIdempotentCommand(dbCommand, defaultWhenNoCommandText: true);
        return await ExecuteWithConnectionAsync(
            connection => connection.Driver.QueryAsync<T>(dbCommand),
            isReadOnlyOrIdempotent).ConfigureAwait(false) ?? new List<T>(0);
    }

    public async Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null)
        where T : class
    {
        INpOnDbCommand command = new NpOnDbCommand(DbType, queryString, parameters ?? []);
        return await QueryAsync<T>(command).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters)
    {
        bool isReadOnlyOrIdempotent = IsLikelyReadOrIdempotentSql(queryString);
        return await ExecuteWithConnectionAsync(connection =>
        {
            INpOnDbCommand command = new NpOnDbCommand(DbType, queryString, parameters);
            return connection.Driver.Execute(command);
        }, isReadOnlyOrIdempotent).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters)
    {
        return await ExecuteWithConnectionAsync(connection =>
        {
            INpOnDbExecFuncCommand execFuncCommand = new NpOnDbExecFuncCommand(DbType, funcName, parameters);
            return connection.Driver.Execute(execFuncCommand);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands)
    {
        return await ExecuteWithConnectionAsync(
            connection => connection.Driver.ExecuteWithTransaction(commands),
            isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }
}
