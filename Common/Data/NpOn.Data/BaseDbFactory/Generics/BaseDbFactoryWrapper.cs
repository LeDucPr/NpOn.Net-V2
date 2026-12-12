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

public abstract class BaseDbFactoryWrapper : IDbFactoryWrapper, IAsyncDisposable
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
            return false;

        ReadOnlySpan<char> sql = commandText.AsSpan();
        int pos = 0;

        // Strip leading comments, whitespace, and optional opening parentheses.
        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos < sql.Length && sql[pos] == '(')
            {
                pos++;
                continue;
            }
            break;
        }

        if (!TryReadIdentifierToken(sql, ref pos, out ReadOnlySpan<char> firstToken))
            return false;

        // Reject multi-statement batches on ALL allowlisted prefixes (skipping string literals & comments).
        if (HasMultipleStatementsIgnoringLiterals(sql, pos))
            return false;

        if (firstToken.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
            return !HasMutatingOrLockingTokensInSelect(sql, pos);

        if (firstToken.Equals("WITH", StringComparison.OrdinalIgnoreCase))
            return !HasMutatingOrLockingTokensInCte(sql, pos);

        if (firstToken.Equals("EXPLAIN", StringComparison.OrdinalIgnoreCase))
        {
            // EXPLAIN ANALYZE actually executes the query (e.g. EXPLAIN ANALYZE DELETE FROM ...).
            return !ContainsKeywordTokenIgnoringLiterals(sql, pos, "ANALYZE")
                   && !HasMutatingOrLockingTokensInCte(sql, pos);
        }

        if (firstToken.Equals("MATCH", StringComparison.OrdinalIgnoreCase))
        {
            // Cypher MATCH ... SET/CREATE/MERGE/DELETE/REMOVE/CALL mutates graph state.
            return !HasMutatingCypherTokens(sql, pos);
        }

        return firstToken.Equals("SHOW", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("DESCRIBE", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("DESC", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("PRAGMA", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("GET", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("PING", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("INFO", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("EXISTS", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("FIND", StringComparison.OrdinalIgnoreCase)
               || firstToken.Equals("COUNT", StringComparison.OrdinalIgnoreCase);
    }

    private static void SkipWhitespaceAndComments(ReadOnlySpan<char> sql, ref int pos)
    {
        while (pos < sql.Length)
        {
            if (char.IsWhiteSpace(sql[pos]))
            {
                pos++;
                continue;
            }

            if (pos + 1 < sql.Length && sql[pos] == '-' && sql[pos + 1] == '-')
            {
                pos += TwoCharAdvance;
                while (pos < sql.Length && sql[pos] != '\n')
                    pos++;
                continue;
            }

            if (pos + 1 < sql.Length && sql[pos] == '/' && sql[pos + 1] == '*')
            {
                pos += TwoCharAdvance;
                while (pos + 1 < sql.Length && !(sql[pos] == '*' && sql[pos + 1] == '/'))
                    pos++;
                pos = pos + 1 < sql.Length ? pos + TwoCharAdvance : sql.Length;
                continue;
            }

            break;
        }
    }

    private static bool SkipQuotedLiteralIfPresent(ReadOnlySpan<char> sql, ref int pos)
    {
        char ch = sql[pos];
        if (ch == '\'' || ch == '"')
        {
            pos++;
            while (pos < sql.Length)
            {
                if (sql[pos] == ch)
                {
                    pos++;
                    if (pos < sql.Length && sql[pos] == ch)
                    {
                        pos++;
                        continue;
                    }
                    break;
                }
                if (ch == '\'' && sql[pos] == '\\' && pos + 1 < sql.Length)
                {
                    pos += TwoCharAdvance;
                    continue;
                }
                pos++;
            }
            return true;
        }

        return false;
    }

    private static bool TryReadIdentifierToken(ReadOnlySpan<char> sql, ref int pos, out ReadOnlySpan<char> token)
    {
        SkipWhitespaceAndComments(sql, ref pos);
        int start = pos;
        while (pos < sql.Length && (char.IsLetterOrDigit(sql[pos]) || sql[pos] == '_'))
            pos++;

        if (pos == start)
        {
            token = ReadOnlySpan<char>.Empty;
            return false;
        }

        token = sql[start..pos];
        return true;
    }

    private static bool HasMultipleStatementsIgnoringLiterals(ReadOnlySpan<char> sql, int startPos)
    {
        int pos = startPos;
        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos >= sql.Length)
                return false;

            if (SkipQuotedLiteralIfPresent(sql, ref pos))
                continue;

            if (sql[pos] == ';')
            {
                pos++;
                SkipWhitespaceAndComments(sql, ref pos);
                if (pos < sql.Length)
                    return true;
                return false;
            }

            pos++;
        }

        return false;
    }

    private static bool ContainsKeywordTokenIgnoringLiterals(ReadOnlySpan<char> sql, int startPos, string keyword)
    {
        int pos = startPos;
        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos >= sql.Length)
                return false;

            if (SkipQuotedLiteralIfPresent(sql, ref pos))
                continue;

            if (char.IsLetter(sql[pos]) || sql[pos] == '_')
            {
                int start = pos;
                while (pos < sql.Length && (char.IsLetterOrDigit(sql[pos]) || sql[pos] == '_'))
                    pos++;
                if (sql[start..pos].Equals(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }

            pos++;
        }

        return false;
    }

    private static bool HasMutatingOrLockingTokensInSelect(ReadOnlySpan<char> sql, int startPos)
    {
        int pos = startPos;
        ReadOnlySpan<char> prevToken = ReadOnlySpan<char>.Empty;

        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos >= sql.Length)
                return false;

            if (SkipQuotedLiteralIfPresent(sql, ref pos))
            {
                prevToken = ReadOnlySpan<char>.Empty;
                continue;
            }

            if (char.IsLetter(sql[pos]) || sql[pos] == '_')
            {
                int start = pos;
                while (pos < sql.Length && (char.IsLetterOrDigit(sql[pos]) || sql[pos] == '_'))
                    pos++;
                ReadOnlySpan<char> tok = sql[start..pos];

                if (tok.Equals("INTO", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("UPDLOCK", StringComparison.OrdinalIgnoreCase)
                    || tok.StartsWith("PG_ADVISORY", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("GET_LOCK", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("RELEASE_LOCK", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // nextval(...) / setval(...) with optional whitespace before '('
                if (tok.Equals("NEXTVAL", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("SETVAL", StringComparison.OrdinalIgnoreCase))
                {
                    int look = pos;
                    SkipWhitespaceAndComments(sql, ref look);
                    if (look < sql.Length && sql[look] == '(')
                        return true;
                }

                // FOR UPDATE / FOR SHARE / FOR NO KEY UPDATE / FOR KEY SHARE (works across newlines/comments)
                if (prevToken.Equals("FOR", StringComparison.OrdinalIgnoreCase)
                    && (tok.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("SHARE", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("NO", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("KEY", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                prevToken = tok;
                continue;
            }

            prevToken = ReadOnlySpan<char>.Empty;
            pos++;
        }

        return false;
    }

    private static bool HasMutatingOrLockingTokensInCte(ReadOnlySpan<char> sql, int startPos)
    {
        if (HasMutatingOrLockingTokensInSelect(sql, startPos))
            return true;

        int pos = startPos;
        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos >= sql.Length)
                return false;

            if (SkipQuotedLiteralIfPresent(sql, ref pos))
                continue;

            if (char.IsLetter(sql[pos]) || sql[pos] == '_')
            {
                int start = pos;
                while (pos < sql.Length && (char.IsLetterOrDigit(sql[pos]) || sql[pos] == '_'))
                    pos++;
                ReadOnlySpan<char> tok = sql[start..pos];

                if (tok.Equals("INSERT", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("DELETE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("MERGE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("CREATE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("ALTER", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("DROP", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("TRUNCATE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("CALL", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                continue;
            }

            pos++;
        }

        return false;
    }

    private static bool HasMutatingCypherTokens(ReadOnlySpan<char> sql, int startPos)
    {
        int pos = startPos;
        while (pos < sql.Length)
        {
            SkipWhitespaceAndComments(sql, ref pos);
            if (pos >= sql.Length)
                return false;

            if (SkipQuotedLiteralIfPresent(sql, ref pos))
                continue;

            if (char.IsLetter(sql[pos]) || sql[pos] == '_')
            {
                int start = pos;
                while (pos < sql.Length && (char.IsLetterOrDigit(sql[pos]) || sql[pos] == '_'))
                    pos++;
                ReadOnlySpan<char> tok = sql[start..pos];

                if (tok.Equals("SET", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("CREATE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("MERGE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("DELETE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("REMOVE", StringComparison.OrdinalIgnoreCase)
                    || tok.Equals("CALL", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                continue;
            }

            pos++;
        }

        return false;
    }

    private static bool IsLikelyReadOrIdempotentCommand(IBaseNpOnDbCommand? dbCommand, bool defaultWhenNoCommandText)
    {
        if (dbCommand != null)
        {
            if (dbCommand.IsIdempotentRead)
                return true;
            if (dbCommand.AccessMode == EDbAccessMode.Write)
                return false;
        }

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

    protected static bool IsConnectionDropOrTransientException(Exception ex, bool isValidSession)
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
    /// Extension seam for resolving the target <see cref="IDbDriverFactory"/> for an operation's access mode.
    /// Defaults to the wrapper's primary <see cref="Factory"/>.
    /// </summary>
    protected virtual IDbDriverFactory ResolveFactory(EDbAccessMode accessMode)
        => Factory ?? throw new InvalidOperationException("Database Factory has not been initialized.");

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
    protected Task<TResult?> ExecuteWithConnectionAsync<TResult>(
        Func<NpOnDbConnection, Task<TResult>> action,
        bool isReadOnlyOrIdempotent) where TResult : class
    {
        var factory = ResolveFactory(isReadOnlyOrIdempotent ? EDbAccessMode.Read : EDbAccessMode.Write);
        return ExecuteOnSpecificFactoryAsync(factory, action, isReadOnlyOrIdempotent);
    }

    /// <summary>
    /// Acquires a connection from the specified <paramref name="factory"/>, executes <paramref name="action"/>,
    /// applies zombie-socket retry policy when <paramref name="isReadOnlyOrIdempotent"/> is true, and always releases the lease.
    /// </summary>
    protected async Task<TResult?> ExecuteOnSpecificFactoryAsync<TResult>(
        IDbDriverFactory factory,
        Func<NpOnDbConnection, Task<TResult>> action,
        bool isReadOnlyOrIdempotent,
        int maxExecutionAttempts = MaxExecutionRetryAttempts) where TResult : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        ObjectDisposedException.ThrowIf(factory.IsDisposed, factory);

        int maxAttempts = Math.Max(FirstAttempt, maxExecutionAttempts);

        for (int attempt = FirstAttempt; attempt <= maxAttempts; attempt++)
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
                                && attempt < maxAttempts;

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

    public virtual Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnExecuteCommand);
        List<INpOnDbCommandParam>? parameters = npOnExecuteCommand.Parameters?.ToList();
        if (npOnExecuteCommand.ExecType == EExecType.ExecFunc)
        {
            INpOnDbExecFuncCommand funcCommand =
                new NpOnDbExecFuncCommand(DbType, npOnExecuteCommand.CommandText, parameters)
                    .WithQueryAccessMode(npOnExecuteCommand.AccessMode);
            return ExecuteAsync(funcCommand);
        }

        INpOnDbCommand sqlCommand =
            new NpOnDbCommand(DbType, npOnExecuteCommand.CommandText, parameters ?? [])
                .WithQueryAccessMode(npOnExecuteCommand.AccessMode);
        return ExecuteAsync(sqlCommand);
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

    public virtual async ValueTask DisposeAsync()
    {
        if (Factory is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (Factory is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
