using System.Runtime.CompilerServices;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonScope;
using Common.Extensions.NpOn.CommonScope.Interfaces;
using Microsoft.Extensions.Logging;

namespace Common.Applications.NpOn.CommonApplication.Services;

/// <summary>
/// Base microservice application handler providing transaction pipeline orchestration
/// and safe exception-to-<see cref="CommonResponse"/> mapping.
/// </summary>
public class CommonService(ILogger logger)
{
    protected async Task<CommonResponse> CommonProcess(
        Func<CommonResponse, NpOnPipelineScope?, Task> processFunc,
        [CallerMemberName] string callerName = "")
    {
        var response = new CommonResponse();
        var pipelineScope = new NpOnPipelineScope(new NpOnServiceTransactionPipeline());
        try
        {
            await processFunc(response, pipelineScope).ConfigureAwait(false);
            var failedPipeline = pipelineScope.FirstFailed()
                ?? (pipelineScope.Current() is { IsCompleted: false } current ? current : null);
            if (failedPipeline != null)
            {
                ApplyFailedPipeline(response, failedPipeline, callerName);
                return response;
            }
        }
        catch (Exception e)
        {
            var (code, safeMessage) = MapException(e, callerName);
            response.SetFail(safeMessage, code);
            logger.LogError(e, "An error occurred in CommonProcess (called by {Caller}, ErrorCode={ErrorCode}): {ErrorMessage}",
                callerName, code, e.Message);
        }

        return response;
    }

    protected async Task<CommonResponse<T>> CommonProcess<T>(
        Func<CommonResponse<T>, NpOnPipelineScope, Task> processFunc,
        [CallerMemberName] string callerName = "")
    {
        var response = new CommonResponse<T>();
        var pipelineScope = new NpOnPipelineScope(new NpOnServiceTransactionPipeline());
        try
        {
            await processFunc(response, pipelineScope).ConfigureAwait(false);
            var failedPipeline = pipelineScope.FirstFailed()
                ?? (pipelineScope.Current() is { IsCompleted: false } current ? current : null);
            if (failedPipeline != null)
            {
                ApplyFailedPipeline(response, failedPipeline, callerName);
                return response;
            }
        }
        catch (Exception e)
        {
            var (code, safeMessage) = MapException(e, callerName);
            response.SetFail(safeMessage, code);
            logger.LogError(e, "An error occurred in CommonProcess (called by {Caller}, ErrorCode={ErrorCode}): {ErrorMessage}",
                callerName, code, e.Message);
        }

        return response;
    }

    protected async Task<CommonResponse<T>> CommonProcess<T>(
        params Func<CommonResponse<T>, Task<(CommonResponse<T> response, EControlFlow flow)>>[] processFunctions)
    {
        var response = new CommonResponse<T>();
        try
        {
            foreach (var processFunc in processFunctions)
            {
                var (resp, flow) = await processFunc(response).ConfigureAwait(false);
                response = resp;
                if (!resp.Status)
                    break;
                if (flow == EControlFlow.Continue)
                    continue;
                if (flow == EControlFlow.Break)
                    break;
            }
        }
        catch (Exception e)
        {
            var (code, safeMessage) = MapException(e, string.Empty);
            response.SetFail(safeMessage, code);
            logger.LogError(e, "An error occurred in CommonProcess (ErrorCode={ErrorCode}): {ErrorMessage}",
                code, e.Message);
        }

        return response;
    }

    protected async Task<CommonResponse<T>> CommonProcess<T>(Func<CommonResponse<T>, Task> processFunc)
    {
        var response = new CommonResponse<T>();
        try
        {
            await processFunc(response).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            var (code, safeMessage) = MapException(e, string.Empty);
            response.SetFail(safeMessage, code);
            logger.LogError(e, "An error occurred in CommonProcess (ErrorCode={ErrorCode}): {ErrorMessage}",
                code, e.Message);
        }

        return response;
    }

    protected async Task<CommonResponse> CommonProcess(Func<CommonResponse, Task> processFunc)
    {
        var response = new CommonResponse();
        try
        {
            await processFunc(response).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            var (code, safeMessage) = MapException(e, string.Empty);
            response.SetFail(safeMessage, code);
            logger.LogError(e, "An error occurred in CommonProcess (ErrorCode={ErrorCode}): {ErrorMessage}",
                code, e.Message);
        }

        return response;
    }

    private void ApplyFailedPipeline(CommonResponse response, INpOnBaseTransactionPipeline failedPipeline, string callerName)
    {
        if (failedPipeline.LastException != null)
        {
            var (code, safeMessage) = MapException(failedPipeline.LastException, callerName);
            logger.LogError(failedPipeline.LastException,
                "Pipeline failed in CommonProcess (called by {Caller}, ErrorCode={ErrorCode}): {ErrorMessage}",
                callerName, code, failedPipeline.LastException.Message);

            if (code == EErrorCode.InternalExceptions &&
                failedPipeline.ErrorCode is { } explicitCode &&
                explicitCode != EErrorCode.InternalExceptions)
            {
                code = explicitCode;
                safeMessage = string.IsNullOrWhiteSpace(failedPipeline.ErrorMessage)
                    ? $"Break in pipeline in Func: {callerName}"
                    : $"Break in pipeline in Func: {callerName}: {failedPipeline.ErrorMessage}";
            }

            response.SetFail(safeMessage, code);
            return;
        }

        if (failedPipeline.ErrorCode.HasValue)
        {
            string failMessage = string.IsNullOrWhiteSpace(failedPipeline.ErrorMessage)
                ? $"Break in pipeline in Func: {callerName}"
                : $"Break in pipeline in Func: {callerName}: {failedPipeline.ErrorMessage}";
            response.SetFail(failMessage, failedPipeline.ErrorCode.Value);
            return;
        }

        string fallbackMessage = string.IsNullOrWhiteSpace(failedPipeline.ErrorMessage)
            ? $"Break in pipeline in Func: {callerName}"
            : $"Break in pipeline in Func: {callerName}: {failedPipeline.ErrorMessage}";
        response.SetFail(fallbackMessage);
    }

    private static (EErrorCode Code, string SafeMessage) MapException(Exception ex, string callerName)
    {
        const int maxTraversalNodes = 64;
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Exception>();
        var traversed = new List<Exception>(8);

        if (visited.Add(ex))
            queue.Enqueue(ex);

        while (queue.Count > 0 && traversed.Count < maxTraversalNodes)
        {
            var current = queue.Dequeue();
            traversed.Add(current);

            if (current is IHasErrorCode hasCode && hasCode.ErrorCode != EErrorCode.InternalExceptions)
                return (hasCode.ErrorCode, current.Message);

            if (current.Data.Contains("ErrorCode") &&
                current.Data["ErrorCode"] is EErrorCode dataCode &&
                dataCode != EErrorCode.InternalExceptions)
                return (dataCode, current.Message);

            if (current is SagaAdapterConflictException ||
                string.Equals(current.GetType().Name, "SagaConcurrencyConflictException", StringComparison.Ordinal))
                return (EErrorCode.ConcurrencyConflict, current.Message);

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

        foreach (var current in traversed)
        {
            switch (current)
            {
                case AggregateException:
                    continue;
                case OperationCanceledException:
                    return (EErrorCode.GrpcCancelled, "The operation was cancelled.");
                case TimeoutException:
                    return (EErrorCode.GrpcDeadlineExceeded, "The operation timed out.");
                case NotSupportedException:
                    return (EErrorCode.GrpcUnimplemented, current.Message);
                case UnauthorizedAccessException:
                    return (EErrorCode.Unauthorized, "Unauthorized access.");
                case ArgumentException:
                    return (EErrorCode.NullRequestExceptions, "Invalid request argument.");
            }
        }

        return (EErrorCode.InternalExceptions,
            string.IsNullOrWhiteSpace(callerName)
                ? "An unexpected internal error occurred."
                : $"An unexpected internal error occurred in {callerName}.");
    }
}
