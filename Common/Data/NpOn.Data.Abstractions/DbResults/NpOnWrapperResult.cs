using System.Diagnostics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
namespace Common.Extensions.NpOn.ICommonDb.DbResults;

public interface INpOnWrapperResult : IDisposable // for pooling
{
    void SetSuccess();
    INpOnWrapperResult SetFail(EDbError error);
    INpOnWrapperResult SetFail(string errorString);
    INpOnWrapperResult SetFail(Exception ex);
    long QueryTimeMilliseconds { get; }
    bool Status { get; }
    string? ErrorMessage => null;
    Exception? LastException => null;
}

public interface INpOnWrapperResult<out TParent, out TChild> : INpOnWrapperResult where TParent : class
{
    TParent Parent { get; }
    TChild Result { get; }
}

public class NpOnWrapperResult : INpOnWrapperResult
{
    private bool _isSuccess = false;
    private string? _errorString = null;
    private Exception? _lastException = null;

    // Stopwatch 
    private readonly Stopwatch _stopwatch;
    private long _queryTimeMilliseconds = 0;
    private bool _isStopped = false;

    public NpOnWrapperResult()
    {
        _stopwatch = Stopwatch.StartNew();
    }

    private void SetStopExecute()
    {
        if (_isStopped)
            return;
        _stopwatch.Stop();
        _queryTimeMilliseconds = _stopwatch.ElapsedMilliseconds;
        _isStopped = !_isStopped;
    }

    public void SetSuccess()
    {
        _errorString = null;
        _lastException = null;
        _isSuccess = true;
        SetStopExecute();
    }
    
    public INpOnWrapperResult SetFail(EDbError error)
    {
        _errorString = error.GetDisplayName();
        _lastException = null;
        _isSuccess = false;
        SetStopExecute();
        return this;
    }

    public INpOnWrapperResult SetFail(Exception ex)
    {
        _errorString = ex.Message;
        _lastException = ex;
        _isSuccess = false;
        SetStopExecute();
        return this;
    }

    public INpOnWrapperResult SetFail(string errorString)
    {
        _errorString = errorString;
        _lastException = null;
        _isSuccess = false;
        SetStopExecute();
        return this;
    }

    public long QueryTimeMilliseconds => _queryTimeMilliseconds;

    public bool Status => _isSuccess;

    public string? ErrorMessage => _errorString;

    public Exception? LastException => _lastException;

    public virtual void Dispose()
    {
        // Default implementation does nothing.
        // Derived classes can override to return to pool or release resources.
    }
}

/// <summary>
/// Lớp bọc chính nhận đối tượng truy vấn 
/// </summary>
/// <typeparam name="TParent"></typeparam>
/// <typeparam name="TChild"></typeparam>
public abstract class NpOnWrapperResult<TParent, TChild>
    : NpOnWrapperResult, INpOnWrapperResult<TParent, TChild> where TParent : class
{
    public TParent Parent { get; }
    private readonly Lazy<TChild> _lazyResult;
    public TChild Result => _lazyResult.Value;

    protected NpOnWrapperResult(TParent parent) : base()
    {
        Parent = parent;
        _lazyResult = new Lazy<TChild>(CreateResult);
    }

    protected abstract TChild CreateResult();
}