using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonScope.Interfaces;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.CommonScope;

public class NpOnDbTransactionPipeline : NpOnDbBaseTransactionPipeline, INpOnDbTransactionPipeline, IAsyncDisposable
{
    // static
    public static readonly NpOnDbTransactionPipeline Empty = new NpOnDbTransactionPipeline();

    private readonly List<IBaseNpOnDbCommand> _commands = new();
    private IDbFactoryWrapper? _dbFactoryWrapper;
    private bool _isRefreshAfterInvoke = true;

    public IReadOnlyList<IBaseNpOnDbCommand> Commands => _commands;

    public NpOnDbTransactionPipeline Register(IDbFactoryWrapper dbFactoryWrapper)
    {
        ArgumentNullException.ThrowIfNull(dbFactoryWrapper);
        _dbFactoryWrapper = dbFactoryWrapper;
        return this;
    }

    public NpOnDbTransactionPipeline Register(IBaseNpOnDbCommand command)
    {
        if (this == Empty) // Do not register to the Empty scope
            return this;
        _commands.Add(command);
        return this;
    }

    public NpOnDbTransactionPipeline SetRefreshAfterInvoke(bool isRefreshAfterInvoke = true)
    {
        _isRefreshAfterInvoke = isRefreshAfterInvoke;
        return this;
    }

    public override async Task<INpOnBaseTransactionPipeline> Invoke()
    {
        await TransactionPipelineWrapper(
            _dbFactoryWrapper,
            _commands,
            transactionProcess: async (factory, cmds) =>
            {
                var results = await factory!.ExecuteWithTransaction(cmds!).ConfigureAwait(false);
                if (results == null)
                {
                    throw new InvalidOperationException("ExecuteWithTransaction returned null result dictionary.");
                }

                try
                {
                    foreach (KeyValuePair<IBaseNpOnDbCommand, INpOnWrapperResult> kvp in results)
                    {
                        if (kvp.Value == null)
                        {
                            throw new InvalidOperationException("Database transaction command returned a null wrapper result.");
                        }

                        if (!kvp.Value.Status)
                        {
                            string detail = kvp.Value.ErrorMessage
                                ?? kvp.Value.LastException?.Message
                                ?? "Database transaction command failed.";
                            if (kvp.Value.LastException != null)
                            {
                                var wrappedEx = new InvalidOperationException(detail, kvp.Value.LastException);
                                if (kvp.Value.LastException.Data.Contains("ErrorCode") &&
                                    kvp.Value.LastException.Data["ErrorCode"] is CommonEnums.EErrorCode innerEc)
                                {
                                    wrappedEx.Data["ErrorCode"] = innerEc;
                                }
                                throw wrappedEx;
                            }
                            throw new InvalidOperationException(detail);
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
            }).ConfigureAwait(false);

        if (_isRefreshAfterInvoke)
        {
            // Clear command list for reuse while preserving _invoked, _isCompleted, _errorMessage, and _lastException
            // so pipelineScope.Current() accurately surfaces failures to CommonService.CommonProcess.
            _commands.Clear();
        }

        return this;
    }

    public async Task InvokeOrThrowAsync()
    {
        if (_invoked && !_isCompleted && _commands.Count == 0)
        {
            if (_lastException != null)
            {
                throw _lastException;
            }
            throw new InvalidOperationException(_errorMessage ?? "Database transaction pipeline failed.");
        }

        await Invoke().ConfigureAwait(false);
        if (!IsCompleted)
        {
            if (_lastException != null)
            {
                throw _lastException;
            }
            throw new InvalidOperationException(_errorMessage ?? "Database transaction pipeline failed.");
        }
    }

    public void Reset()
    {
        base.BaseRefresh();
        _commands.Clear();
    }

    public ValueTask DisposeAsync()
    {
        _commands.Clear();
        return ValueTask.CompletedTask;
    }
}
