using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Common.Extensions.NpOn.BaseDbFactory.FactoryResults;

public interface IDbDriverFactory
{
    #region properties

    /// <summary>
    /// Available connection
    /// </summary>
    public int GetAliveConnectionNumbers { get; }

    public long ConnectionTimeoutSessions();

    public int GetConnectionNumbers { get; }
    public EDb GetDbType();

    /// <summary> List of valid connections. </summary>
    public List<NpOnDbConnection>? ValidConnections { get; }

    public NpOnDbConnection? FirstValidConnection { get; }
    public string DriverOptionKey { get; }

    /// <summary> Active pooling strategy for this factory. </summary>
    public EDbPoolStrategy PoolStrategy => GetDbType().GetPoolStrategy();

    /// <summary> Maximum idle duration before a pooled connection is evicted. </summary>
    public TimeSpan ConnectionIdleLifetime
    {
        get => TimeSpan.FromSeconds(BaseDbDriverFactory.DefaultConnectionIdleLifetimeSeconds);
        set { }
    }

    /// <summary> Maximum lifetime before a pooled connection is recycled. </summary>
    public TimeSpan ConnectionMaxLifetime
    {
        get => TimeSpan.FromSeconds(BaseDbDriverFactory.DefaultConnectionMaxLifetimeSeconds);
        set { }
    }

    /// <summary> Retrieves an available connection from the pool. </summary>
    ValueTask<NpOnDbConnection?> GetConnectionAsync();

    /// <summary> Retrieves an available connection from the pool with cancellation support. </summary>
    ValueTask<NpOnDbConnection?> GetConnectionAsync(CancellationToken cancellationToken)
        => GetConnectionAsync();

    /// <summary> Returns the connection to the pool. </summary>
    void ReleaseConnection(NpOnDbConnection connection);

    /// <summary> Returns the connection to the pool asynchronously. </summary>
    ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection)
    {
        if (connection != null)
        {
            ReleaseConnection(connection);
        }

        return ValueTask.CompletedTask;
    }

    #endregion properties


    #region Create Connections

    IDbDriverFactory WithDatabaseType(EDb eDb);
    IDbDriverFactory WithOption(INpOnConnectOption option);
    IDbDriverFactory CreateConnections(int connectionNumber = 1);
    Task<IDbDriverFactory> Reset(bool isResetParameters = false);

    Task<int> OpenConnections(int connectionNumber = 1, bool isAutoFixConnectionNumber = true,
        bool isUseException = false);

    #endregion Create Connections
}

public abstract class BaseDbDriverFactory : IDbDriverFactory
{
    #region constants

    internal const int DefaultConnectionIdleLifetimeSeconds = 45;
    internal const int DefaultConnectionMaxLifetimeSeconds = 300;
    private const int DefaultConnectionNumber = 1;
    private const int MinPoolSize = 1;
    private const int DefaultConnectionTimeoutSeconds = 30;
    private const int SingletonLockCount = 1;
    private const int ZeroCount = 0;
    private const int SingleConnectionCount = 1;

    #endregion constants


    #region private parameters

    protected EDb? DbType;
    protected INpOnConnectOption? Option;
    private int? _connectionNumber;

    // LIFO stack for hot connections (BoundedFactoryPool) or closed shells (NativeDriverPool).
    private readonly ConcurrentStack<NpOnDbConnection> _idleConnections = new();
    private int _idleCount;

    // MultiplexedSingleton state: single shared connection initialized/reconnected under a 1-slot lock.
    private readonly SemaphoreSlim _singletonInitLock = new(SingletonLockCount, SingletonLockCount);
    private NpOnDbConnection? _singletonConnection;

    // BoundedFactoryPool state: hard-capped permit semaphore + reference-identity lease tracking.
    private SemaphoreSlim _poolSemaphore = new(MinPoolSize, MinPoolSize);
    private readonly ConcurrentDictionary<NpOnDbConnection, SemaphoreSlim> _checkedOutConnections =
        new(ReferenceEqualityComparer.Instance);

    // Lazy driver strategy probe state (never opens sockets in constructor).
    private readonly object _strategyInitLock = new();
    private bool _strategyResolved;
    private EDbPoolStrategy? _driverPreferredPoolStrategy;
    private NpOnDbConnection? _initialShell;

    private int MaxPoolSize => Math.Max(MinPoolSize, _connectionNumber ?? DefaultConnectionNumber);

    #endregion private parameters


    #region implement properties

    private readonly ILogger<BaseDbDriverFactory> _logger = new Logger<BaseDbDriverFactory>(new NullLoggerFactory());
    private List<NpOnDbConnection>? _connections;

    public TimeSpan ConnectionIdleLifetime { get; set; } =
        TimeSpan.FromSeconds(DefaultConnectionIdleLifetimeSeconds);

    public TimeSpan ConnectionMaxLifetime { get; set; } =
        TimeSpan.FromSeconds(DefaultConnectionMaxLifetimeSeconds);

    public virtual EDbPoolStrategy PoolStrategy => ResolvePoolStrategy();

    public int GetAliveConnectionNumbers => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true }
                ? SingleConnectionCount
                : ZeroCount,
        EDbPoolStrategy.BoundedFactoryPool =>
            _idleConnections.Count(c => c.Driver.IsValidSession)
            + _checkedOutConnections.Keys.Count(c => c.Driver.IsValidSession),
        _ => _connections?.Count(c => c.Driver.IsValidSession) ?? ZeroCount,
    };

    public int GetConnectionNumbers => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) != null ? SingleConnectionCount : ZeroCount,
        EDbPoolStrategy.BoundedFactoryPool =>
            Volatile.Read(ref _idleCount) + _checkedOutConnections.Count,
        _ => _connections?.Count ?? ZeroCount,
    };

    public EDb GetDbType() => DbType ?? EDb.Unknown;

    public List<NpOnDbConnection>? ValidConnections => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true } singleton
                ? [singleton]
                : [],
        EDbPoolStrategy.BoundedFactoryPool =>
            [.. _idleConnections.Where(c => c.Driver.IsValidSession),
             .. _checkedOutConnections.Keys.Where(c => c.Driver.IsValidSession)],
        _ => _connections?.Where(c => c.Driver.IsValidSession).ToList(),
    };

    public NpOnDbConnection? FirstValidConnection => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true } singleton
                ? singleton
                : null,
        EDbPoolStrategy.BoundedFactoryPool =>
            _idleConnections.FirstOrDefault(c => c.Driver.IsValidSession)
            ?? _checkedOutConnections.Keys.FirstOrDefault(c => c.Driver.IsValidSession),
        _ => _connections?.FirstOrDefault(c => c.Driver.IsValidSession),
    };

    public string DriverOptionKey => Option?.Code ?? throw new Exception(EDbError.Connection.GetDisplayName());

    #endregion implement properties


    #region Create Connections

    public long ConnectionTimeoutSessions() => Option?.ConnectionTimeoutSessions ?? DefaultConnectionTimeoutSeconds;

    public BaseDbDriverFactory(EDb dbType, INpOnConnectOption option, int connectionNumber = DefaultConnectionNumber)
    {
        if (!option.IsConnectValid())
            throw new ArgumentException("Config Option for Database is Invalid.", nameof(option));
        DbType = dbType;
        Option = option;
        _connectionNumber = connectionNumber;
        SelfCreateConnections(EConnectLink.SelfValidateConnection.GetDisplayName());
    }

    public IDbDriverFactory WithDatabaseType(EDb eDb)
    {
        DbType = eDb;
        SelfCreateConnections(EConnectLink.SelfValidateConnection.GetDisplayName());
        return this;
    }

    public IDbDriverFactory WithOption(INpOnConnectOption option)
    {
        Option = option;
        SelfCreateConnections(EConnectLink.SelfValidateConnection.GetDisplayName());
        return this;
    }

    public IDbDriverFactory CreateConnections(int connectionNumber = DefaultConnectionNumber)
    {
        _connectionNumber = connectionNumber;
        SelfCreateConnections(EConnectLink.SelfValidateConnection.GetDisplayName());
        return this;
    }

    public async Task<IDbDriverFactory> Reset(bool isResetParameters = false)
    {
        if (isResetParameters)
        {
            DbType = null;
            Option = null;
            _connectionNumber = null;
        }

        lock (_strategyInitLock)
        {
            _strategyResolved = false;
            _driverPreferredPoolStrategy = null;
        }

        var initialShell = Interlocked.Exchange(ref _initialShell, null);
        if (initialShell != null)
        {
            await SafeCloseAndDisposeAsync(initialShell).ConfigureAwait(false);
        }

        var singleton = Interlocked.Exchange(ref _singletonConnection, null);
        if (singleton != null)
        {
            await SafeCloseAndDisposeAsync(singleton).ConfigureAwait(false);
        }

        while (TryPopIdle(out var idleConnection))
        {
            await SafeCloseAndDisposeAsync(idleConnection).ConfigureAwait(false);
        }

        if (_connections != null)
        {
            foreach (var connection in _connections)
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
            }

            _connections.Clear();
        }

        int nextPoolSize = MaxPoolSize;
        Volatile.Write(ref _poolSemaphore, new SemaphoreSlim(nextPoolSize, nextPoolSize));

        return this;
    }

    public async Task<int> OpenConnections(int connectionNumber = DefaultConnectionNumber,
        bool isAutoFixConnectionNumber = true,
        bool isUseException = false)
    {
        try
        {
            if (DbType == null || Option == null)
                throw new InvalidOperationException("Connection factory has not been initialized.");

            if (connectionNumber > MaxPoolSize && !isAutoFixConnectionNumber)
                throw new InvalidOperationException(
                    "The number of connections attempted to be initiated has exceeded the limit.");

            var strategy = PoolStrategy;
            var connection = await GetConnectionAsync(CancellationToken.None).ConfigureAwait(false);
            if (connection == null || !connection.Driver.IsValidSession)
            {
                if (isUseException)
                    throw new InvalidOperationException("Cannot open any Connections");
                return ZeroCount;
            }

            if (strategy != EDbPoolStrategy.MultiplexedSingleton)
            {
                await ReleaseConnectionAsync(connection).ConfigureAwait(false);
            }

            return strategy == EDbPoolStrategy.NativeDriverPool
                ? SingleConnectionCount
                : Math.Max(SingleConnectionCount, GetAliveConnectionNumbers);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to open DB connections.");
            if (isUseException)
                throw new InvalidOperationException("Cannot open any Connections", exception);
            return ZeroCount;
        }
    }

    protected abstract NpOnDbConnection InitConnection();

    /// <summary>
    /// Retrieves an available connection according to the active <see cref="PoolStrategy"/>.
    /// </summary>
    public ValueTask<NpOnDbConnection?> GetConnectionAsync()
        => GetConnectionAsync(CancellationToken.None);

    /// <summary>
    /// Retrieves an available connection with native cancellation support according to <see cref="PoolStrategy"/>.
    /// </summary>
    public ValueTask<NpOnDbConnection?> GetConnectionAsync(CancellationToken cancellationToken)
    {
        var strategy = PoolStrategy;

        if (strategy == EDbPoolStrategy.MultiplexedSingleton)
        {
            var existing = Volatile.Read(ref _singletonConnection);
            if (existing is { Driver.IsValidSession: true })
            {
                existing.Driver.TouchLastUsed();
                existing.Driver.ResetSessionTimeout();
                return ValueTask.FromResult<NpOnDbConnection?>(existing);
            }

            return GetMultiplexedSingletonSlowAsync(cancellationToken);
        }

        return strategy == EDbPoolStrategy.NativeDriverPool
            ? GetNativeDriverConnectionAsync(cancellationToken)
            : GetBoundedPoolConnectionAsync(cancellationToken);
    }

    /// <summary>
    /// Returns the connection to the pool synchronously.
    /// </summary>
    public void ReleaseConnection(NpOnDbConnection? connection)
    {
        if (connection == null) return;

        var releaseTask = ReleaseConnectionAsync(connection);
        if (!releaseTask.IsCompletedSuccessfully)
        {
            releaseTask.AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// Returns the connection to the pool asynchronously according to <see cref="PoolStrategy"/>.
    /// </summary>
    public ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection)
    {
        if (connection == null)
        {
            return ValueTask.CompletedTask;
        }

        var strategy = PoolStrategy;
        if (strategy == EDbPoolStrategy.MultiplexedSingleton)
        {
            if (connection.Driver.IsValidSession)
            {
                connection.Driver.TouchLastUsed();
                return ValueTask.CompletedTask;
            }

            return InvalidateSingletonConnectionAsync(connection);
        }

        return strategy == EDbPoolStrategy.NativeDriverPool
            ? ReleaseNativeDriverConnectionAsync(connection)
            : ReleaseBoundedPoolConnectionAsync(connection);
    }

    #region Strategy Implementations

    private async ValueTask<NpOnDbConnection?> GetNativeDriverConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = TryPopIdle(out var recycledShell)
            ? recycledShell
            : TakeInitialShellOrCreate();

        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            connection.Driver.IsBusy = true;
            connection.Driver.TouchLastUsed();
            connection.Driver.ResetSessionTimeout();
            return connection;
        }
        catch
        {
            await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask ReleaseNativeDriverConnectionAsync(NpOnDbConnection connection)
    {
        try
        {
            await SafeCloseAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            connection.Driver.IsBusy = false;
            connection.Driver.TouchLastUsed();
        }

        if (!TryPushIdleIfUnderCapacity(connection, MaxPoolSize))
        {
            await SafeDisposeDriverAsync(connection).ConfigureAwait(false);
        }
    }

    private async ValueTask<NpOnDbConnection?> GetMultiplexedSingletonSlowAsync(CancellationToken cancellationToken)
    {
        await _singletonInitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref _singletonConnection);
            if (current is { Driver.IsValidSession: true })
            {
                current.Driver.TouchLastUsed();
                current.Driver.ResetSessionTimeout();
                return current;
            }

            if (current != null)
            {
                Volatile.Write(ref _singletonConnection, null);
                await SafeCloseAndDisposeAsync(current).ConfigureAwait(false);
            }

            var fresh = TakeInitialShellOrCreate();
            try
            {
                await fresh.OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                throw;
            }

            fresh.Driver.TouchLastUsed();
            fresh.Driver.ResetSessionTimeout();
            Volatile.Write(ref _singletonConnection, fresh);
            return fresh;
        }
        finally
        {
            _singletonInitLock.Release();
        }
    }

    private async ValueTask InvalidateSingletonConnectionAsync(NpOnDbConnection connection)
    {
        var previous = Interlocked.CompareExchange(ref _singletonConnection, null, connection);
        if (ReferenceEquals(previous, connection))
        {
            await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
        }
    }

    private async ValueTask<NpOnDbConnection?> GetBoundedPoolConnectionAsync(CancellationToken cancellationToken)
    {
        var semaphore = Volatile.Read(ref _poolSemaphore);
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            DateTime nowUtc = DateTime.UtcNow;
            TimeSpan idleLifetime = ConnectionIdleLifetime;
            TimeSpan maxLifetime = ConnectionMaxLifetime;

            while (TryPopIdle(out var pooled))
            {
                bool isExpired = (idleLifetime > TimeSpan.Zero && (nowUtc - pooled.Driver.LastUsedUtc) > idleLifetime)
                                 || (maxLifetime > TimeSpan.Zero && (nowUtc - pooled.Driver.CreatedUtc) > maxLifetime);

                if (!isExpired && pooled.Driver.IsValidSession)
                {
                    pooled.Driver.IsBusy = true;
                    pooled.Driver.TouchLastUsed();
                    pooled.Driver.ResetSessionTimeout();
                    _checkedOutConnections[pooled] = semaphore;
                    return pooled;
                }

                await SafeCloseAndDisposeAsync(pooled).ConfigureAwait(false);
            }

            var fresh = TakeInitialShellOrCreate();
            try
            {
                await fresh.OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                throw;
            }

            fresh.Driver.IsBusy = true;
            fresh.Driver.TouchLastUsed();
            fresh.Driver.ResetSessionTimeout();
            _checkedOutConnections[fresh] = semaphore;
            return fresh;
        }
        catch
        {
            semaphore.Release();
            throw;
        }
    }

    private async ValueTask ReleaseBoundedPoolConnectionAsync(NpOnDbConnection connection)
    {
        // Idempotent lease removal: a duplicate release NEVER over-releases the semaphore
        // and never interferes with another caller that may have already re-acquired the connection.
        if (!_checkedOutConnections.TryRemove(connection, out var leaseSemaphore))
        {
            return;
        }

        try
        {
            connection.Driver.TouchLastUsed();
            connection.Driver.ResetSessionTimeout();
            connection.Driver.IsBusy = false;

            var currentSemaphore = Volatile.Read(ref _poolSemaphore);
            bool isSamePoolGeneration = ReferenceEquals(leaseSemaphore, currentSemaphore);
            TimeSpan maxLifetime = ConnectionMaxLifetime;
            bool isExpired = maxLifetime > TimeSpan.Zero
                             && (DateTime.UtcNow - connection.Driver.CreatedUtc) >= maxLifetime;

            if (isSamePoolGeneration
                && connection.Driver.IsValidSession
                && !isExpired
                && TryPushIdleIfUnderCapacity(connection, MaxPoolSize))
            {
                return;
            }

            await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            leaseSemaphore.Release();
        }
    }

    #endregion Strategy Implementations


    #region Helpers

    private EDbPoolStrategy ResolvePoolStrategy()
    {
        if (Volatile.Read(ref _strategyResolved))
        {
            return _driverPreferredPoolStrategy ?? GetDbType().GetPoolStrategy();
        }

        if (DbType == null || Option == null)
        {
            return GetDbType().GetPoolStrategy();
        }

        lock (_strategyInitLock)
        {
            if (_strategyResolved)
            {
                return _driverPreferredPoolStrategy ?? GetDbType().GetPoolStrategy();
            }

            try
            {
                var probeShell = InitConnection();
                if (probeShell != null)
                {
                    _driverPreferredPoolStrategy = probeShell.Driver.PreferredPoolStrategy;
                    var previousShell = Interlocked.Exchange(ref _initialShell, probeShell);
                    if (previousShell != null)
                    {
                        _ = SafeCloseAndDisposeAsync(previousShell);
                    }
                }

                Volatile.Write(ref _strategyResolved, true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Deferred pool strategy probe until driver initialization is ready.");
                return GetDbType().GetPoolStrategy();
            }

            return _driverPreferredPoolStrategy ?? GetDbType().GetPoolStrategy();
        }
    }

    private NpOnDbConnection TakeInitialShellOrCreate()
    {
        var initial = Interlocked.Exchange(ref _initialShell, null);
        if (initial != null)
        {
            return initial;
        }

        var created = InitConnection();
        if (created == null)
        {
            throw new NotSupportedException($"The database type '{DbType}' is not supported.");
        }

        return created;
    }

    private bool TryPopIdle(out NpOnDbConnection connection)
    {
        if (_idleConnections.TryPop(out connection!))
        {
            Interlocked.Decrement(ref _idleCount);
            return true;
        }

        return false;
    }

    private bool TryPushIdleIfUnderCapacity(NpOnDbConnection connection, int maxCapacity)
    {
        while (true)
        {
            int current = Volatile.Read(ref _idleCount);
            if (current >= maxCapacity)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _idleCount, current + SingleConnectionCount, current) == current)
            {
                _idleConnections.Push(connection);
                return true;
            }
        }
    }

    private async Task SafeCloseAsync(NpOnDbConnection connection)
    {
        try
        {
            await connection.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error while closing DB connection.");
        }
    }

    private async Task SafeDisposeDriverAsync(NpOnDbConnection connection)
    {
        try
        {
            if (connection.Driver is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error while disposing DB driver.");
        }
    }

    private async Task SafeCloseAndDisposeAsync(NpOnDbConnection connection)
    {
        await SafeCloseAsync(connection).ConfigureAwait(false);
        await SafeDisposeDriverAsync(connection).ConfigureAwait(false);
    }

    private IDbDriverFactory SelfCreateConnections(string? eValidateString)
    {
        try
        {
            if (DbType == null)
            {
                throw new InvalidOperationException(
                    "Database type has not been set. Call WithDatabaseType() before creating connections.");
            }

            if (Option == null)
            {
                throw new InvalidOperationException(
                    "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
            }

            bool validateOption = eValidateString == null
                ? !Option.IsValid()
                : !Option.IsValidRequireFromBase(eValidateString);
            if (validateOption)
            {
                throw new InvalidOperationException(
                    "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
            }

            if (_connectionNumber == null)
            {
                throw new InvalidOperationException(
                    "Connection number have not been set or are invalid. Call CreateConnections() before creating connections.");
            }

            if (typeof(INpOnConnectOption) == Option.GetType())
            {
                throw new TypeInitializationException(typeof(INpOnConnectOption).ToString(),
                    new Exception("Need to configure driver correctly"));
            }

            lock (_strategyInitLock)
            {
                _strategyResolved = false;
                _driverPreferredPoolStrategy = null;
            }

            var oldInitialShell = Interlocked.Exchange(ref _initialShell, null);
            if (oldInitialShell != null)
            {
                _ = SafeCloseAndDisposeAsync(oldInitialShell);
            }

            var oldSingleton = Interlocked.Exchange(ref _singletonConnection, null);
            if (oldSingleton != null)
            {
                _ = SafeCloseAndDisposeAsync(oldSingleton);
            }

            while (TryPopIdle(out var oldIdle))
            {
                _ = SafeCloseAndDisposeAsync(oldIdle);
            }

            _connections = [];

            // Reinitialize the BoundedFactoryPool semaphore whenever pool size changes.
            // NativeDriverPool and MultiplexedSingleton do NOT pre-open sockets here.
            int maxPoolSize = MaxPoolSize;
            Volatile.Write(ref _poolSemaphore, new SemaphoreSlim(maxPoolSize, maxPoolSize));
        }
        catch (ArgumentException exception)
        {
            _logger.LogError(exception.Message);
        }
        catch (NotImplementedException exception)
        {
            _logger.LogError(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogError(exception.Message);
        }

        return this;
    }

    #endregion Helpers

    #endregion Create Connections
}
