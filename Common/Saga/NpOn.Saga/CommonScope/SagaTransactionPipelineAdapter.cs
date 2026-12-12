using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonScope;
using Common.Extensions.NpOn.CommonScope.Interfaces;

namespace Common.Extensions.NpOn.Saga.CommonScope;

/// <summary>
/// Bridges <see cref="NpOnBaseTransactionPipeline"/> (<c>NpOn.CommonScope</c>) and <see cref="SagaTransactionBuilder"/>
/// inside <c>NpOn.Saga</c>, ensuring <c>Controllers/NpOn.SSO</c> never acquires transitive DB driver dependencies.
/// </summary>
public sealed class SagaTransactionPipelineAdapter : NpOnBaseTransactionPipeline
{
    private readonly Func<SagaTransactionBuilder> _builderFactory;
    public SagaCommitResult? LastCommitResult { get; private set; }

    public SagaTransactionPipelineAdapter(SagaTransactionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builderFactory = () => builder;
    }

    public SagaTransactionPipelineAdapter(Func<SagaTransactionBuilder> builderFactory)
    {
        _builderFactory = builderFactory ?? throw new ArgumentNullException(nameof(builderFactory));
    }

    public override async Task<INpOnBaseTransactionPipeline> Invoke()
    {
        _invoked = true;
        _isCompleted = false;
        _errorMessage = null;
        _lastException = null;
        _errorCode = null;
        LastCommitResult = null;

        try
        {
            var builder = _builderFactory();
            LastCommitResult = await builder.CommitOrThrowAsync().ConfigureAwait(false);
            _isCompleted = LastCommitResult.Succeeded;
            if (!_isCompleted)
            {
                _errorMessage = "Saga transaction commit returned Succeeded=false.";
                _errorCode = EErrorCode.InternalExceptions;
            }
        }
        catch (SagaConcurrencyConflictException ex)
        {
            _isCompleted = false;
            _errorMessage = ex.Message;
            _lastException = ex;
            _errorCode = EErrorCode.ConcurrencyConflict;
        }
        catch (NotSupportedException ex)
        {
            _isCompleted = false;
            _errorMessage = ex.Message;
            _lastException = ex;
            _errorCode = EErrorCode.GrpcUnimplemented;
        }
        catch (Exception ex)
        {
            _isCompleted = false;
            _errorMessage = ex.Message;
            _lastException = ex;
            _errorCode = TryExtractErrorCode(ex) ?? EErrorCode.InternalExceptions;
        }

        return this;
    }
}

public static class SagaPipelineScopeExtensions
{
    public static Task<INpOnBaseTransactionPipeline?> WithSagaStep(
        this NpOnPipelineScope scope,
        SagaTransactionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(builder);
        return scope.Next(new SagaTransactionPipelineAdapter(builder));
    }
}
