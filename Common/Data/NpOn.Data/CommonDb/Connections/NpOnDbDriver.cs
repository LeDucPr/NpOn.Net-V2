using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.Transactions;

namespace Common.Extensions.NpOn.CommonDb.Connections;

public abstract class NpOnDbDriver : INpOnDbDriver, IAsyncDisposable
{
    private const int NotDisposedState = 0;
    private const int DisposedState = 1;

    private int _disposedState = NotDisposedState;
    private long _createdUtcTicks = DateTime.UtcNow.Ticks;
    private long _lastUsedUtcTicks = DateTime.UtcNow.Ticks;

    public abstract string Name { get; set; }
    public abstract string Version { get; set; }
    public abstract bool IsValidSession { get; }
    public virtual INpOnConnectOption Option { get; }
    public abstract Task ConnectAsync(CancellationToken cancellationToken);
    private Timer? _idleTimer;
    private readonly object _timerLock = new object();

    public bool IsBusy { get; set; } = false;

    public virtual DateTime CreatedUtc => new(Volatile.Read(ref _createdUtcTicks), DateTimeKind.Utc);
    public virtual DateTime LastUsedUtc => new(Volatile.Read(ref _lastUsedUtcTicks), DateTimeKind.Utc);
    public virtual EDbPoolStrategy? PreferredPoolStrategy => null;

    public virtual void TouchLastUsed()
    {
        Volatile.Write(ref _lastUsedUtcTicks, DateTime.UtcNow.Ticks);
    }

    public virtual object? GetConnection()
    {
        throw new NotImplementedException("Need to override this method");
    }

    protected void StartSelfDestructTimer()
    {
        var timeoutSeconds = Option.ConnectionTimeoutSessions;
        if (timeoutSeconds <= 0) return;

        lock (_timerLock)
        {
            _idleTimer ??= new Timer(CheckIdleTimeout, null, TimeSpan.FromSeconds(timeoutSeconds), TimeSpan.FromSeconds(timeoutSeconds));
        }
    }

    private void CheckIdleTimeout(object? state)
    {
        if (Option.IsExpired && IsValidSession && !IsBusy)
        {
            _ = DisconnectAsync();
        }
    }

    public void ResetSessionTimeout()
    {
        TouchLastUsed();
        Option?.ResetSessionTimeout();
    }


    public abstract Task DisconnectAsync();

    public virtual Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        throw new NotImplementedException("Need to override this method");
    }

    public virtual async Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand? command) where T : class
    {
        var result = await Execute(command).ConfigureAwait(false);
        return result.ToList<T>() ?? new List<T>(0);
    }

    public virtual Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException("Need to override this method");
    }

    protected NpOnDbDriver(INpOnConnectOption option)
    {
        if (!option.IsValid() && !option.IsValidRequireFromBase(EConnectLink.SelfValidateConnection.GetDisplayName()))
            return;
        Option = option;
        StartSelfDestructTimer();
    }


    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore();
        GC.SuppressFinalize(this);
    }

    protected virtual async ValueTask DisposeAsyncCore()
    {
        if (Interlocked.Exchange(ref _disposedState, DisposedState) != NotDisposedState)
        {
            return;
        }

        lock (_timerLock)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
        }

        await DisconnectAsync().ConfigureAwait(false);
    }


    public virtual Task<bool> IsAliveAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(IsValidSession && Volatile.Read(ref _disposedState) == NotDisposedState);

    /// <summary>
    /// Classifies a command into <see cref="EDbAccessMode.Read"/> or <see cref="EDbAccessMode.Write"/> (Primary).
    /// </summary>
    public virtual EDbAccessMode ClassifyCommand(IBaseNpOnDbCommand? command)
        => command?.AccessMode == EDbAccessMode.Read ? EDbAccessMode.Read : EDbAccessMode.Write;


    protected virtual Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException("Need to override this method");
    }

    protected async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> TransactionWrapper(
        Func<INpOnDbTransaction, Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>>> transactionProcess,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await CreateTransaction(cancellationToken);
        try
        {
            var results = await transactionProcess(transaction);
            if (results.Any(result => !result.Value.Status))
                await transaction.RollbackAsync(cancellationToken);
            else 
                await transaction.CommitAsync(cancellationToken);
            return results;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }
}