using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonScope.Interfaces;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Extensions.NpOn.CommonScope;

public abstract class NpOnBaseTransactionPipeline : INpOnBaseTransactionPipeline
{
    protected bool _invoked; // = false;
    protected bool _isCompleted;
    protected string? _errorMessage;
    protected Exception? _lastException;
    protected EErrorCode? _errorCode;
    protected INpOnBaseTransactionPipeline? _next;

    public void Next(INpOnBaseTransactionPipeline nextTransactionPipeline)
    {
        _next = nextTransactionPipeline;
    }

    protected virtual void BaseRefresh()
    {
        _invoked = false;
        _isCompleted = false;
        _errorMessage = null;
        _lastException = null;
        _errorCode = null;
    }

    public abstract Task<INpOnBaseTransactionPipeline> Invoke();

    public async Task<INpOnBaseTransactionPipeline> Next(INpOnBaseTransactionPipeline? nextTransactionPipeline,
        bool isNext = false)
    {
        _next = nextTransactionPipeline;
        if (isNext)
            await Invoke().ConfigureAwait(false);
        return nextTransactionPipeline ?? this;
    }

    public bool IsCompleted => _isCompleted | !_invoked; // Avoid error when not yet invoked
    public string? ErrorMessage => _errorMessage;
    public Exception? LastException => _lastException;
    public EErrorCode? ErrorCode => _errorCode;

    protected async Task TransactionPipelineWrapper(
        IDbFactoryWrapper? dbFactoryWrapper,
        IEnumerable<IBaseNpOnDbCommand>? commands,
        Func<IDbFactoryWrapper?, IEnumerable<IBaseNpOnDbCommand>?, Task> transactionProcess)
    {
        _invoked = true;
        _isCompleted = false;
        _errorMessage = null;
        _lastException = null;
        _errorCode = null;

        try
        {
            var commandList = commands?.ToList();
            if (dbFactoryWrapper == null)
            {
                _isCompleted = false;
                _errorMessage = "IDbFactoryWrapper is null";
                return;
            }

            if (commandList is not { Count: > 0 })
            {
                _isCompleted = false;
                _errorMessage = "Commands is null or empty";
                return;
            }

            await transactionProcess(dbFactoryWrapper, commandList).ConfigureAwait(false);
            _isCompleted = true;
        }
        catch (Exception ex)
        {
            _isCompleted = false;
            _errorMessage = ex.Message;
            _lastException = ex;
            _errorCode = TryExtractErrorCode(ex);
        }
    }

    protected async Task GeneralPipelineWrapper(Func<Task<bool>>? processFunc)
    {
        _invoked = true;
        _isCompleted = false;
        _errorMessage = null;
        _lastException = null;
        _errorCode = null;

        try
        {
            if (processFunc == null)
            {
                _isCompleted = true;
                return;
            }

            var ok = await processFunc().ConfigureAwait(false);
            _isCompleted = ok;

            if (!ok)
            {
                _errorMessage = "Pipeline step returned false";
            }
        }
        catch (Exception ex)
        {
            _isCompleted = false;
            _errorMessage = $"Pipeline step failed: {ex.Message}";
            _lastException = ex;
            _errorCode = TryExtractErrorCode(ex);
        }
    }

    protected static EErrorCode? TryExtractErrorCode(Exception ex)
    {
        const int maxTraversalNodes = 64;
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Exception>();
        int visitedCount = 0;

        if (visited.Add(ex))
            queue.Enqueue(ex);

        while (queue.Count > 0 && visitedCount < maxTraversalNodes)
        {
            var current = queue.Dequeue();
            visitedCount++;

            if (current is IHasErrorCode hasCode && hasCode.ErrorCode != EErrorCode.InternalExceptions)
                return hasCode.ErrorCode;

            if (current.Data.Contains("ErrorCode") &&
                current.Data["ErrorCode"] is EErrorCode ec &&
                ec != EErrorCode.InternalExceptions)
                return ec;

            if (current is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                {
                    if (inner != null && visited.Add(inner))
                        queue.Enqueue(inner);
                }
            }

            if (current.InnerException != null && visited.Add(current.InnerException))
                queue.Enqueue(current.InnerException);
        }

        return null;
    }
}
