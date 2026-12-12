using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Extensions.NpOn.CommonScope;

/// <summary>
/// Base transaction pipeline for UDAL database command batches, isolating database factory
/// and command dependencies inside <c>NpOn.Data</c> so <see cref="NpOnBaseTransactionPipeline"/>
/// in <c>NpOn.Core</c> stays free of data-access types.
/// </summary>
public abstract class NpOnDbBaseTransactionPipeline : NpOnBaseTransactionPipeline
{
    /// <summary>
    /// Executes a database transaction delegate with unified validation, completion tracking,
    /// and exception error-code extraction.
    /// </summary>
    protected async Task TransactionPipelineWrapper(
        IDbFactoryWrapper? dbFactoryWrapper,
        IEnumerable<IBaseNpOnDbCommand>? commands,
        Func<IDbFactoryWrapper?, IEnumerable<IBaseNpOnDbCommand>?, Task> transactionProcess)
    {
        ArgumentNullException.ThrowIfNull(transactionProcess);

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
}
