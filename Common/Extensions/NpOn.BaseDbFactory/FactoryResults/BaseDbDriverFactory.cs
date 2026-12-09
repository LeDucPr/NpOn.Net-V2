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

    /// <summary> Indicates whether this factory has been disposed. </summary>
    public bool IsDisposed => false;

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

public abstract class BaseDbDriverFactory : IDbDriverFactory, IAsyncDisposable, IDisposable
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
    private const int UnsetPoolStrategy = -1;
    private const int UnsetDbType = -1;
    private const long UnsetConnectionNumber = long.MinValue;

    #endregion constants


    #region nested types

    private sealed class BoundedPoolGeneration
    {
        public SemaphoreSlim Semaphore { get; }
        public ConcurrentStack<NpOnDbConnection> IdleConnections { get; } = new();
        public int IdleCount;
        private volatile bool _isRetired;

        public BoundedPoolGeneration(int maxPoolSize)
        {
            int capped = Math.Max(MinPoolSize, maxPoolSize);
            Semaphore = new SemaphoreSlim(capped, capped);
        }

        public bool IsRetired => _isRetired;

        public void Retire() => _isRetired = true;

        public bool TryPopIdle(out NpOnDbConnection connection)
        {
            if (IdleConnections.TryPop(out connection!))
            {
                Interlocked.Decrement(ref IdleCount);
                return true;
            }

            return false;
        }

        public bool TryPushIdleIfUnderCapacity(NpOnDbConnection connection, int maxCapacity)
        {
            while (true)
            {
                if (_isRetired)
                {
                    return false;
                }

                int current = Volatile.Read(ref IdleCount);
                if (current >= maxCapacity)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref IdleCount, current + SingleConnectionCount, current) == current)
                {
                    IdleConnections.Push(connection);
                    return true;
                }
            }
        }
    }

    private sealed class NativePoolGeneration
    {
        public ConcurrentStack<NpOnDbConnection> IdleConnections { get; } = new();
        public int IdleCount;
        private volatile bool _isRetired;

        public bool IsRetired => _isRetired;

        public void Retire() => _isRetired = true;

        public bool TryPopIdle(out NpOnDbConnection connection)
        {
            if (IdleConnections.TryPop(out connection!))
            {
                Interlocked.Decrement(ref IdleCount);
                return true;
            }

            return false;
        }

        public bool TryPushIdleIfUnderCapacity(NpOnDbConnection connection, int maxCapacity)
        {
            while (true)
            {
                if (_isRetired)
                {
                    return false;
                }

                int current = Volatile.Read(ref IdleCount);
                if (current >= maxCapacity)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref IdleCount, current + SingleConnectionCount, current) == current)
                {
                    IdleConnections.Push(connection);
                    return true;
                }
            }
        }
    }

    #endregion nested types


    #region private parameters

    private int _dbType = UnsetDbType;
    private INpOnConnectOption? _option;
    private long _connectionNumber = UnsetConnectionNumber;

    protected EDb? DbType
    {
        get
        {
            int raw = Volatile.Read(ref _dbType);
            return raw >= ZeroCount ? (EDb)raw : null;
        }
        set => Volatile.Write(ref _dbType, value.HasValue ? (int)value.Value : UnsetDbType);
    }

    protected INpOnConnectOption? Option
    {
        get => Volatile.Read(ref _option);
        set => Volatile.Write(ref _option, value);
    }

    private int? ConnectionNumber
    {
        get
        {
            long raw = Interlocked.Read(ref _connectionNumber);
            return raw == UnsetConnectionNumber ? null : (int)raw;
        }
        set => Interlocked.Exchange(ref _connectionNumber, value.HasValue ? value.Value : UnsetConnectionNumber);
    }

    // NativeDriverPool state: generation-isolated LIFO stack for closed driver shells + reference-identity lease tracking.
    private NativePoolGeneration _nativePoolGeneration = new();
    private readonly ConcurrentDictionary<NpOnDbConnection, NativePoolGeneration> _checkedOutNativeConnections =
        new(ReferenceEqualityComparer.Instance);

    // MultiplexedSingleton state: single shared connection initialized/reconnected under a 1-slot lock + generation fence.
    private readonly SemaphoreSlim _singletonInitLock = new(SingletonLockCount, SingletonLockCount);
    private NpOnDbConnection? _singletonConnection;
    private long _singletonGeneration;

    // BoundedFactoryPool state: generation-isolated semaphore + idle stack + reference-identity lease tracking.
    private BoundedPoolGeneration _poolGeneration = new(MinPoolSize);
    private readonly ConcurrentDictionary<NpOnDbConnection, BoundedPoolGeneration> _checkedOutConnections =
        new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<Task, byte> _pendingBackgroundDisposes = new();
    private readonly object _disposeTaskLock = new();
    private Task? _disposeTask;
    private int _activeSelfCreateCount;
    private int _isDisposed;

    // Lazy driver strategy probe state (never opens sockets in constructor).
    private readonly object _strategyInitLock = new();
    private bool _strategyResolved;
    private int _driverPreferredPoolStrategy = UnsetPoolStrategy;
    private NpOnDbConnection? _initialShell;

    private int MaxPoolSize => Math.Max(MinPoolSize, ConnectionNumber ?? DefaultConnectionNumber);

    #endregion private parameters


    #region implement properties

    private readonly ILogger<BaseDbDriverFactory> _logger = new Logger<BaseDbDriverFactory>(new NullLoggerFactory());
    private List<NpOnDbConnection>? _connections;

    public TimeSpan ConnectionIdleLifetime { get; set; } =
        TimeSpan.FromSeconds(DefaultConnectionIdleLifetimeSeconds);

    public TimeSpan ConnectionMaxLifetime { get; set; } =
        TimeSpan.FromSeconds(DefaultConnectionMaxLifetimeSeconds);

    public bool IsDisposed => Volatile.Read(ref _isDisposed) != ZeroCount;

    public virtual EDbPoolStrategy PoolStrategy => ResolvePoolStrategy();

    public int GetAliveConnectionNumbers => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true }
                ? SingleConnectionCount
                : ZeroCount,
        EDbPoolStrategy.BoundedFactoryPool =>
            Volatile.Read(ref _poolGeneration).IdleConnections.Count(c => c.Driver.IsValidSession)
            + _checkedOutConnections.Keys.Count(c => c.Driver.IsValidSession),
        _ => Volatile.Read(ref _connections)?.Count(c => c.Driver.IsValidSession) ?? ZeroCount,
    };

    public int GetConnectionNumbers => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) != null ? SingleConnectionCount : ZeroCount,
        EDbPoolStrategy.BoundedFactoryPool =>
            Volatile.Read(ref Volatile.Read(ref _poolGeneration).IdleCount) + _checkedOutConnections.Count,
        _ => Volatile.Read(ref _connections)?.Count ?? ZeroCount,
    };

    public EDb GetDbType() => DbType ?? EDb.Unknown;

    public List<NpOnDbConnection>? ValidConnections => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true } singleton
                ? [singleton]
                : [],
        EDbPoolStrategy.BoundedFactoryPool =>
            [.. Volatile.Read(ref _poolGeneration).IdleConnections.Where(c => c.Driver.IsValidSession),
             .. _checkedOutConnections.Keys.Where(c => c.Driver.IsValidSession)],
        _ => Volatile.Read(ref _connections)?.Where(c => c.Driver.IsValidSession).ToList(),
    };

    public NpOnDbConnection? FirstValidConnection => PoolStrategy switch
    {
        EDbPoolStrategy.MultiplexedSingleton =>
            Volatile.Read(ref _singletonConnection) is { Driver.IsValidSession: true } singleton
                ? singleton
                : null,
        EDbPoolStrategy.BoundedFactoryPool =>
            Volatile.Read(ref _poolGeneration).IdleConnections.FirstOrDefault(c => c.Driver.IsValidSession)
            ?? _checkedOutConnections.Keys.FirstOrDefault(c => c.Driver.IsValidSession),
        _ => Volatile.Read(ref _connections)?.FirstOrDefault(c => c.Driver.IsValidSession),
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
        ConnectionNumber = connectionNumber;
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
        ConnectionNumber = connectionNumber;
        SelfCreateConnections(EConnectLink.SelfValidateConnection.GetDisplayName());
        return this;
    }

    public async Task<IDbDriverFactory> Reset(bool isResetParameters = false)
    {
        if (Volatile.Read(ref _isDisposed) != ZeroCount)
        {
            await DisposeAsync().ConfigureAwait(false);
            return this;
        }

        if (isResetParameters)
        {
            DbType = null;
            Option = null;
            ConnectionNumber = null;
        }

        bool isDisposedDuringReset = false;
        lock (_strategyInitLock)
        {
            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                Volatile.Write(ref _strategyResolved, true);
                isDisposedDuringReset = true;
            }
            else
            {
                Volatile.Write(ref _strategyResolved, false);
                Volatile.Write(ref _driverPreferredPoolStrategy, UnsetPoolStrategy);
            }
        }

        if (isDisposedDuringReset)
        {
            await DisposeAsync().ConfigureAwait(false);
            return this;
        }

        var initialShell = Interlocked.Exchange(ref _initialShell, null);
        if (initialShell != null)
        {
            await SafeCloseAndDisposeAsync(initialShell).ConfigureAwait(false);
        }

        Interlocked.Increment(ref _singletonGeneration);
        var singleton = Interlocked.Exchange(ref _singletonConnection, null);
        if (singleton != null)
        {
            await SafeCloseAndDisposeAsync(singleton).ConfigureAwait(false);
        }

        int nextPoolSize = MaxPoolSize;
        var nextGen = new BoundedPoolGeneration(nextPoolSize);
        var oldGen = Interlocked.Exchange(ref _poolGeneration, nextGen);
        oldGen.Retire();

        while (oldGen.TryPopIdle(out var idleConnection))
        {
            await SafeCloseAndDisposeAsync(idleConnection).ConfigureAwait(false);
        }

        var nextNativeGen = new NativePoolGeneration();
        var oldNativeGen = Interlocked.Exchange(ref _nativePoolGeneration, nextNativeGen);
        oldNativeGen.Retire();

        while (oldNativeGen.TryPopIdle(out var nativeIdleConnection))
        {
            await SafeCloseAndDisposeAsync(nativeIdleConnection).ConfigureAwait(false);
        }

        var connections = Interlocked.Exchange(ref _connections, null);
        if (connections != null)
        {
            foreach (var connection in connections)
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
            }
        }

        if (Volatile.Read(ref _isDisposed) != ZeroCount)
        {
            lock (_strategyInitLock)
            {
                Volatile.Write(ref _strategyResolved, true);
            }

            nextGen.Retire();
            while (nextGen.TryPopIdle(out var lateIdle))
            {
                await SafeCloseAndDisposeAsync(lateIdle).ConfigureAwait(false);
            }

            nextNativeGen.Retire();
            while (nextNativeGen.TryPopIdle(out var lateNativeIdle))
            {
                await SafeCloseAndDisposeAsync(lateNativeIdle).ConfigureAwait(false);
            }

            await DisposeAsync().ConfigureAwait(false);
        }

        return this;
    }

    public ValueTask DisposeAsync()
    {
        Task disposeTask;
        lock (_disposeTaskLock)
        {
            if (_disposeTask == null)
            {
                Interlocked.Exchange(ref _isDisposed, SingleConnectionCount);
                _disposeTask = DrainDisposedFactoryAndSuppressFinalizeAsync();
            }

            disposeTask = _disposeTask;
        }

        return new ValueTask(disposeTask);
    }

    private async Task DrainDisposedFactoryAndSuppressFinalizeAsync()
    {
        await DrainDisposedFactoryAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private async Task DrainDisposedFactoryAsync()
    {
        while (Volatile.Read(ref _activeSelfCreateCount) > ZeroCount)
        {
            await Task.Yield();
        }

        lock (_strategyInitLock)
        {
            // Barrier: ensure any in-flight ResolvePoolStrategy finishes publishing/tracking _initialShell
            // and prevent subsequent PoolStrategy reads from probing InitConnection() on a disposed factory.
            Volatile.Write(ref _strategyResolved, true);
        }

        var currentGen = Volatile.Read(ref _poolGeneration);
        currentGen.Retire();

        while (currentGen.TryPopIdle(out var idleConnection))
        {
            await SafeCloseAndDisposeAsync(idleConnection).ConfigureAwait(false);
        }

        var currentNativeGen = Volatile.Read(ref _nativePoolGeneration);
        currentNativeGen.Retire();

        while (currentNativeGen.TryPopIdle(out var nativeIdleConnection))
        {
            await SafeCloseAndDisposeAsync(nativeIdleConnection).ConfigureAwait(false);
        }

        var initialShell = Interlocked.Exchange(ref _initialShell, null);
        if (initialShell != null)
        {
            await SafeCloseAndDisposeAsync(initialShell).ConfigureAwait(false);
        }

        Interlocked.Increment(ref _singletonGeneration);
        var singleton = Interlocked.Exchange(ref _singletonConnection, null);
        if (singleton != null)
        {
            await SafeCloseAndDisposeAsync(singleton).ConfigureAwait(false);
        }

        var connections = Interlocked.Exchange(ref _connections, null);
        if (connections != null)
        {
            foreach (var connection in connections)
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
            }
        }

        await AwaitPendingBackgroundDisposesAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        var disposeTask = DisposeAsync();
        if (!disposeTask.IsCompletedSuccessfully)
        {
            disposeTask.AsTask().GetAwaiter().GetResult();
        }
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

            if (strategy != EDbPoolStrategy.MultiplexedSingleton
                || _checkedOutNativeConnections.ContainsKey(connection)
                || _checkedOutConnections.ContainsKey(connection))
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
        if (Volatile.Read(ref _isDisposed) != ZeroCount)
        {
            return ValueTask.FromException<NpOnDbConnection?>(new ObjectDisposedException(GetType().Name));
        }

        var strategy = PoolStrategy;

        if (strategy == EDbPoolStrategy.MultiplexedSingleton)
        {
            var existing = Volatile.Read(ref _singletonConnection);
            if (existing is { Driver.IsValidSession: true })
            {
                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    return ValueTask.FromException<NpOnDbConnection?>(new ObjectDisposedException(GetType().Name));
                }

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
    /// Returns the connection to the pool asynchronously according to active lease ownership or <see cref="PoolStrategy"/>.
    /// </summary>
    public ValueTask ReleaseConnectionAsync(NpOnDbConnection? connection)
    {
        if (connection == null)
        {
            return ValueTask.CompletedTask;
        }

        if (_checkedOutNativeConnections.ContainsKey(connection))
        {
            return ReleaseNativeDriverConnectionAsync(connection);
        }

        if (_checkedOutConnections.ContainsKey(connection))
        {
            return ReleaseBoundedPoolConnectionAsync(connection);
        }

        if (ReferenceEquals(Volatile.Read(ref _singletonConnection), connection))
        {
            if (connection.Driver.IsValidSession)
            {
                connection.Driver.TouchLastUsed();
                return ValueTask.CompletedTask;
            }

            return InvalidateSingletonConnectionAsync(connection);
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
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                throw new ObjectDisposedException(GetType().Name);
            }

            var gen = Volatile.Read(ref _nativePoolGeneration);
            if (gen.IsRetired)
            {
                continue;
            }

            NpOnDbConnection connection;
            if (gen.TryPopIdle(out var recycledShell))
            {
                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    await SafeCloseAndDisposeAsync(recycledShell).ConfigureAwait(false);
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _nativePoolGeneration)))
                {
                    await SafeCloseAndDisposeAsync(recycledShell).ConfigureAwait(false);
                    continue;
                }

                connection = recycledShell;
            }
            else
            {
                connection = TakeInitialShellOrCreate();
            }

            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
                throw;
            }

            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
                throw new ObjectDisposedException(GetType().Name);
            }

            if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _nativePoolGeneration)))
            {
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
                continue;
            }

            connection.Driver.IsBusy = true;
            connection.Driver.TouchLastUsed();
            connection.Driver.ResetSessionTimeout();
            _checkedOutNativeConnections[connection] = gen;

            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                _checkedOutNativeConnections.TryRemove(connection, out _);
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
                throw new ObjectDisposedException(GetType().Name);
            }

            if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _nativePoolGeneration)))
            {
                _checkedOutNativeConnections.TryRemove(connection, out _);
                await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
                continue;
            }

            return connection;
        }
    }

    private async ValueTask ReleaseNativeDriverConnectionAsync(NpOnDbConnection connection)
    {
        if (!_checkedOutNativeConnections.TryRemove(connection, out var leaseGen))
        {
            return;
        }

        try
        {
            await SafeCloseAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            connection.Driver.IsBusy = false;
            connection.Driver.TouchLastUsed();
        }

        if (Volatile.Read(ref _isDisposed) == ZeroCount
            && !leaseGen.IsRetired
            && ReferenceEquals(leaseGen, Volatile.Read(ref _nativePoolGeneration))
            && leaseGen.TryPushIdleIfUnderCapacity(connection, MaxPoolSize))
        {
            if (Volatile.Read(ref _isDisposed) == ZeroCount
                && !leaseGen.IsRetired
                && ReferenceEquals(leaseGen, Volatile.Read(ref _nativePoolGeneration)))
            {
                return;
            }

            while (leaseGen.TryPopIdle(out var stale))
            {
                await SafeCloseAndDisposeAsync(stale).ConfigureAwait(false);
            }

            return;
        }

        await SafeDisposeDriverAsync(connection).ConfigureAwait(false);
    }

    private async ValueTask<NpOnDbConnection?> GetMultiplexedSingletonSlowAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                throw new ObjectDisposedException(GetType().Name);
            }

            await _singletonInitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    throw new ObjectDisposedException(GetType().Name);
                }

                long genBeforeOpen = Volatile.Read(ref _singletonGeneration);
                var current = Volatile.Read(ref _singletonConnection);
                if (current is { Driver.IsValidSession: true })
                {
                    current.Driver.TouchLastUsed();
                    current.Driver.ResetSessionTimeout();
                    return current;
                }

                if (current != null)
                {
                    if (ReferenceEquals(
                            Interlocked.CompareExchange(ref _singletonConnection, null, current),
                            current))
                    {
                        await SafeCloseAndDisposeAsync(current).ConfigureAwait(false);
                    }
                }

                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (Volatile.Read(ref _singletonGeneration) != genBeforeOpen)
                {
                    continue;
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

                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (Volatile.Read(ref _singletonGeneration) != genBeforeOpen)
                {
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    continue;
                }

                fresh.Driver.TouchLastUsed();
                fresh.Driver.ResetSessionTimeout();

                var existing = Interlocked.CompareExchange(ref _singletonConnection, fresh, null);
                if (existing != null)
                {
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    continue;
                }

                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    if (ReferenceEquals(
                            Interlocked.CompareExchange(ref _singletonConnection, null, fresh),
                            fresh))
                    {
                        await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    }

                    throw new ObjectDisposedException(GetType().Name);
                }

                if (Volatile.Read(ref _singletonGeneration) != genBeforeOpen)
                {
                    if (ReferenceEquals(
                            Interlocked.CompareExchange(ref _singletonConnection, null, fresh),
                            fresh))
                    {
                        await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    }

                    continue;
                }

                return fresh;
            }
            finally
            {
                _singletonInitLock.Release();
            }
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
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _isDisposed) != ZeroCount)
            {
                throw new ObjectDisposedException(GetType().Name);
            }

            var gen = Volatile.Read(ref _poolGeneration);
            await gen.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            bool handedOffToCaller = false;
            try
            {
                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                {
                    continue;
                }

                DateTime nowUtc = DateTime.UtcNow;
                TimeSpan idleLifetime = ConnectionIdleLifetime;
                TimeSpan maxLifetime = ConnectionMaxLifetime;

                while (gen.TryPopIdle(out var pooled))
                {
                    if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                    {
                        await SafeCloseAndDisposeAsync(pooled).ConfigureAwait(false);
                        pooled = null;
                        break;
                    }

                    bool isExpired = (idleLifetime > TimeSpan.Zero && (nowUtc - pooled.Driver.LastUsedUtc) > idleLifetime)
                                     || (maxLifetime > TimeSpan.Zero && (nowUtc - pooled.Driver.CreatedUtc) > maxLifetime);

                    if (!isExpired && pooled.Driver.IsValidSession)
                    {
                        pooled.Driver.IsBusy = true;
                        pooled.Driver.TouchLastUsed();
                        pooled.Driver.ResetSessionTimeout();
                        _checkedOutConnections[pooled] = gen;

                        if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                        {
                            _checkedOutConnections.TryRemove(pooled, out _);
                            await SafeCloseAndDisposeAsync(pooled).ConfigureAwait(false);
                            pooled = null;
                            break;
                        }

                        handedOffToCaller = true;
                        return pooled;
                    }

                    await SafeCloseAndDisposeAsync(pooled).ConfigureAwait(false);
                }

                if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                {
                    continue;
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

                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                {
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    continue;
                }

                fresh.Driver.IsBusy = true;
                fresh.Driver.TouchLastUsed();
                fresh.Driver.ResetSessionTimeout();
                _checkedOutConnections[fresh] = gen;

                if (gen.IsRetired || !ReferenceEquals(gen, Volatile.Read(ref _poolGeneration)))
                {
                    _checkedOutConnections.TryRemove(fresh, out _);
                    await SafeCloseAndDisposeAsync(fresh).ConfigureAwait(false);
                    continue;
                }

                handedOffToCaller = true;
                return fresh;
            }
            finally
            {
                if (!handedOffToCaller)
                {
                    ReleaseSemaphoreSafely(gen.Semaphore);
                }
            }
        }
    }

    private async ValueTask ReleaseBoundedPoolConnectionAsync(NpOnDbConnection connection)
    {
        // Idempotent lease removal: a duplicate release NEVER over-releases the semaphore
        // and never interferes with another caller that may have already re-acquired the connection.
        if (!_checkedOutConnections.TryRemove(connection, out var leaseGen))
        {
            return;
        }

        try
        {
            connection.Driver.TouchLastUsed();
            connection.Driver.ResetSessionTimeout();
            connection.Driver.IsBusy = false;

            TimeSpan maxLifetime = ConnectionMaxLifetime;
            bool isExpired = maxLifetime > TimeSpan.Zero
                             && (DateTime.UtcNow - connection.Driver.CreatedUtc) >= maxLifetime;

            if (Volatile.Read(ref _isDisposed) == ZeroCount
                && !leaseGen.IsRetired
                && ReferenceEquals(leaseGen, Volatile.Read(ref _poolGeneration))
                && connection.Driver.IsValidSession
                && !isExpired
                && leaseGen.TryPushIdleIfUnderCapacity(connection, MaxPoolSize))
            {
                if (Volatile.Read(ref _isDisposed) == ZeroCount
                    && !leaseGen.IsRetired
                    && ReferenceEquals(leaseGen, Volatile.Read(ref _poolGeneration)))
                {
                    return;
                }

                // Reset/SelfCreateConnections/Dispose retired leaseGen concurrently with our push.
                // Drain ONLY leaseGen.IdleConnections so zero pre-Reset connections survive and newGen is untouched.
                while (leaseGen.TryPopIdle(out var stale))
                {
                    await SafeCloseAndDisposeAsync(stale).ConfigureAwait(false);
                }

                return;
            }

            await SafeCloseAndDisposeAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            ReleaseSemaphoreSafely(leaseGen.Semaphore);
        }
    }

    #endregion Strategy Implementations


    #region Helpers

    private EDbPoolStrategy ReadCachedPoolStrategyOrFallback()
    {
        int cached = Volatile.Read(ref _driverPreferredPoolStrategy);
        return cached >= ZeroCount ? (EDbPoolStrategy)cached : GetDbType().GetPoolStrategy();
    }

    private EDbPoolStrategy ResolvePoolStrategy()
    {
        if (Volatile.Read(ref _isDisposed) != ZeroCount)
        {
            return ReadCachedPoolStrategyOrFallback();
        }

        if (Volatile.Read(ref _strategyResolved))
        {
            return ReadCachedPoolStrategyOrFallback();
        }

        if (DbType == null || Option == null)
        {
            return GetDbType().GetPoolStrategy();
        }

        lock (_strategyInitLock)
        {
            if (Volatile.Read(ref _isDisposed) != ZeroCount || Volatile.Read(ref _strategyResolved))
            {
                return ReadCachedPoolStrategyOrFallback();
            }

            try
            {
                var probeShell = InitConnection();
                if (probeShell != null)
                {
                    EDbPoolStrategy? preferred = probeShell.Driver.PreferredPoolStrategy;
                    Volatile.Write(ref _driverPreferredPoolStrategy,
                        preferred.HasValue ? (int)preferred.Value : UnsetPoolStrategy);
                    if (Volatile.Read(ref _isDisposed) != ZeroCount)
                    {
                        TrackBackgroundDispose(SafeCloseAndDisposeAsync(probeShell));
                    }
                    else
                    {
                        var previousShell = Interlocked.Exchange(ref _initialShell, probeShell);
                        if (previousShell != null)
                        {
                            TrackBackgroundDispose(SafeCloseAndDisposeAsync(previousShell));
                        }

                        if (Volatile.Read(ref _isDisposed) != ZeroCount)
                        {
                            var lateShell = Interlocked.Exchange(ref _initialShell, null);
                            if (lateShell != null)
                            {
                                TrackBackgroundDispose(SafeCloseAndDisposeAsync(lateShell));
                            }
                        }
                    }
                }

                Volatile.Write(ref _strategyResolved, true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Deferred pool strategy probe until driver initialization is ready.");
                return GetDbType().GetPoolStrategy();
            }

            return ReadCachedPoolStrategyOrFallback();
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

    private void TrackBackgroundDispose(Task disposeTask)
    {
        if (disposeTask.IsCompleted)
        {
            return;
        }

        _pendingBackgroundDisposes.TryAdd(disposeTask, byte.MinValue);
        _ = disposeTask.ContinueWith(
            static (completedTask, state) =>
            {
                var pending = (ConcurrentDictionary<Task, byte>)state!;
                pending.TryRemove(completedTask, out _);
            },
            _pendingBackgroundDisposes,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task AwaitPendingBackgroundDisposesAsync()
    {
        while (Volatile.Read(ref _activeSelfCreateCount) > ZeroCount || !_pendingBackgroundDisposes.IsEmpty)
        {
            if (Volatile.Read(ref _activeSelfCreateCount) > ZeroCount)
            {
                await Task.Yield();
                continue;
            }

            var snapshot = _pendingBackgroundDisposes.Keys.ToArray();
            if (snapshot.Length == ZeroCount)
            {
                if (Volatile.Read(ref _activeSelfCreateCount) == ZeroCount && _pendingBackgroundDisposes.IsEmpty)
                {
                    break;
                }

                continue;
            }

            await Task.WhenAll(snapshot).ConfigureAwait(false);
        }
    }

    private static void ReleaseSemaphoreSafely(SemaphoreSlim? semaphore)
    {
        if (semaphore == null)
        {
            return;
        }

        try
        {
            semaphore.Release();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SemaphoreFullException)
        {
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

            if (ConnectionNumber == null)
            {
                throw new InvalidOperationException(
                    "Connection number have not been set or are invalid. Call CreateConnections() before creating connections.");
            }

            if (typeof(INpOnConnectOption) == Option.GetType())
            {
                throw new TypeInitializationException(typeof(INpOnConnectOption).ToString(),
                    new Exception("Need to configure driver correctly"));
            }

            Interlocked.Increment(ref _activeSelfCreateCount);
            try
            {
                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    DrainDisposedFactoryFireAndForget();
                    return this;
                }

                bool isDisposedBeforeStrategyReset = false;
                lock (_strategyInitLock)
                {
                    if (Volatile.Read(ref _isDisposed) != ZeroCount)
                    {
                        Volatile.Write(ref _strategyResolved, true);
                        isDisposedBeforeStrategyReset = true;
                    }
                    else
                    {
                        Volatile.Write(ref _strategyResolved, false);
                        Volatile.Write(ref _driverPreferredPoolStrategy, UnsetPoolStrategy);
                    }
                }

                if (isDisposedBeforeStrategyReset)
                {
                    DrainDisposedFactoryFireAndForget();
                    return this;
                }

                var oldInitialShell = Interlocked.Exchange(ref _initialShell, null);
                if (oldInitialShell != null)
                {
                    TrackBackgroundDispose(SafeCloseAndDisposeAsync(oldInitialShell));
                }

                Interlocked.Increment(ref _singletonGeneration);
                var oldSingleton = Interlocked.Exchange(ref _singletonConnection, null);
                if (oldSingleton != null)
                {
                    TrackBackgroundDispose(SafeCloseAndDisposeAsync(oldSingleton));
                }

                // Atomically swap BoundedPoolGeneration and NativePoolGeneration and retire old generations
                // before draining idle connections so concurrent Get/Release calls are generation-isolated.
                // NativeDriverPool and MultiplexedSingleton do NOT pre-open sockets here.
                int maxPoolSize = MaxPoolSize;
                var nextGen = new BoundedPoolGeneration(maxPoolSize);
                var oldGen = Interlocked.Exchange(ref _poolGeneration, nextGen);
                oldGen.Retire();

                while (oldGen.TryPopIdle(out var oldIdle))
                {
                    TrackBackgroundDispose(SafeCloseAndDisposeAsync(oldIdle));
                }

                var nextNativeGen = new NativePoolGeneration();
                var oldNativeGen = Interlocked.Exchange(ref _nativePoolGeneration, nextNativeGen);
                oldNativeGen.Retire();

                while (oldNativeGen.TryPopIdle(out var oldNativeIdle))
                {
                    TrackBackgroundDispose(SafeCloseAndDisposeAsync(oldNativeIdle));
                }

                List<NpOnDbConnection> newConnections = [];
                var previousConnections = Interlocked.Exchange(ref _connections, newConnections);
                if (previousConnections is { Count: > ZeroCount })
                {
                    foreach (var previousConnection in previousConnections)
                    {
                        TrackBackgroundDispose(SafeCloseAndDisposeAsync(previousConnection));
                    }
                }

                if (Volatile.Read(ref _isDisposed) != ZeroCount)
                {
                    nextGen.Retire();
                    while (nextGen.TryPopIdle(out var lateIdle))
                    {
                        TrackBackgroundDispose(SafeCloseAndDisposeAsync(lateIdle));
                    }

                    nextNativeGen.Retire();
                    while (nextNativeGen.TryPopIdle(out var lateNativeIdle))
                    {
                        TrackBackgroundDispose(SafeCloseAndDisposeAsync(lateNativeIdle));
                    }

                    DrainDisposedFactoryFireAndForget();
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeSelfCreateCount);
            }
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

    private void DrainDisposedFactoryFireAndForget()
    {
        lock (_strategyInitLock)
        {
            Volatile.Write(ref _strategyResolved, true);
        }

        var currentGen = Volatile.Read(ref _poolGeneration);
        currentGen.Retire();

        while (currentGen.TryPopIdle(out var idleConnection))
        {
            TrackBackgroundDispose(SafeCloseAndDisposeAsync(idleConnection));
        }

        var currentNativeGen = Volatile.Read(ref _nativePoolGeneration);
        currentNativeGen.Retire();

        while (currentNativeGen.TryPopIdle(out var nativeIdleConnection))
        {
            TrackBackgroundDispose(SafeCloseAndDisposeAsync(nativeIdleConnection));
        }

        var initialShell = Interlocked.Exchange(ref _initialShell, null);
        if (initialShell != null)
        {
            TrackBackgroundDispose(SafeCloseAndDisposeAsync(initialShell));
        }

        Interlocked.Increment(ref _singletonGeneration);
        var singleton = Interlocked.Exchange(ref _singletonConnection, null);
        if (singleton != null)
        {
            TrackBackgroundDispose(SafeCloseAndDisposeAsync(singleton));
        }

        var connections = Interlocked.Exchange(ref _connections, null);
        if (connections is { Count: > ZeroCount })
        {
            foreach (var connection in connections)
            {
                TrackBackgroundDispose(SafeCloseAndDisposeAsync(connection));
            }
        }
    }

    #endregion Helpers

    #endregion Create Connections
}
