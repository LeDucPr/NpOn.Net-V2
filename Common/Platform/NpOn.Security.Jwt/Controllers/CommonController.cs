using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Controllers;

/// <summary>
/// Base MVC controller providing unified exception handling, trace-ID header propagation, and scoped logging.
/// </summary>
public class CommonController(
    ILogger<CommonController> logger,
    ContextService contextService) : ControllerBase
{
    protected Task<CommonApiResponse<T>> ProcessRequest<T>(Func<CommonApiResponse<T>, Task> processFunc) =>
        ProcessRequest(null, processFunc);

    protected async Task<CommonApiResponse<T>> ProcessRequest<T>(
        object? request,
        Func<CommonApiResponse<T>, Task> processFunc)
    {
        _ = request;
        string traceId = ResolveActiveTraceId();
        var response = new CommonApiResponse<T> { TraceId = traceId };

        try
        {
            await processFunc(response);
        }
        catch (Exception ex)
        {
            HandlerException(ex, response);
        }

        if (string.IsNullOrWhiteSpace(response.TraceId))
            response.TraceId = traceId;
        ApplyTraceResponseHeaders(response.TraceId);

        return response;
    }

    protected async Task<CommonApiResponse> ProcessRequest(Func<CommonApiResponse, Task> processFunc)
    {
        string traceId = ResolveActiveTraceId();
        var response = new CommonApiResponse { TraceId = traceId };

        try
        {
            await processFunc(response);
        }
        catch (Exception ex)
        {
            HandlerException(ex, response);
        }

        if (string.IsNullOrWhiteSpace(response.TraceId))
            response.TraceId = traceId;
        ApplyTraceResponseHeaders(response.TraceId);

        return response;
    }

    private string ResolveActiveTraceId()
    {
        string ambient = AmbientTraceContext.CurrentTraceId;
        if (!string.IsNullOrWhiteSpace(ambient))
            return ambient;

        var activity = Activity.Current;
        if (activity != null && activity.TraceId != default)
            return activity.TraceId.ToString();

        return HttpContext?.TraceIdentifier ?? string.Empty;
    }

    private void ApplyTraceResponseHeaders(string? traceId)
    {
        var headers = HttpContext?.Response?.Headers;
        if (headers == null)
            return;

        if (!string.IsNullOrWhiteSpace(traceId) && !headers.ContainsKey("X-Trace-Id"))
            headers["X-Trace-Id"] = traceId;

        string correlationId = AmbientTraceContext.CurrentCorrelationId;
        if (!string.IsNullOrWhiteSpace(correlationId) && !headers.ContainsKey("X-Correlation-Id"))
            headers["X-Correlation-Id"] = correlationId;
    }

    protected void HandlerException<T>(Exception e, CommonApiResponse<T> response)
    {
        if (e is RpcException { StatusCode: Grpc.Core.StatusCode.Unauthenticated })
        {
            response.SetFail(EErrorCode.Unauthorized);
            return;
        }

        LogError(e);
        if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            ExceptionDispatchInfo.Capture(e).Throw();

        response.SetFail(EErrorCode.InternalExceptions);
    }

    protected void HandlerException(Exception e, CommonApiResponse response)
    {
        if (e is RpcException { StatusCode: Grpc.Core.StatusCode.Unauthenticated })
        {
            response.SetFail(EErrorCode.Unauthorized);
            return;
        }

        LogError(e);
        if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            ExceptionDispatchInfo.Capture(e).Throw();

        response.SetFail(EErrorCode.InternalExceptions);
    }

    protected IActionResult HandlerException(Exception e)
    {
        LogError(e);
        if (e is RpcException { StatusCode: Grpc.Core.StatusCode.Unauthenticated })
        {
            return Redirect(EApplicationConfiguration.UnauthenticatedAccountUrl.GetAppSettingConfig()
                .AsDefaultString());
        }

        if (EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            ExceptionDispatchInfo.Capture(e).Throw();

        return Redirect(EApplicationConfiguration.ExceptionUrl.GetAppSettingConfig().AsDefaultString());
    }

    #region Log

    protected void LogError(Exception exception, string message)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError(exception, "CommonController Exception {Message}", message);
        }
    }

    protected void LogError(Exception exception, string message, params object?[] args)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError(exception, "CommonController Exception {Message}", [..(object[])[message], ..args]);
        }
    }

    protected void LogError(Exception exception, params object?[] args)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError(exception, "CommonController Exception {Message}", args);
        }
    }

    protected void LogError(Exception exception)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError(exception, "CommonController Exception {Message}", exception.Message);
        }
    }

    protected void LogError(IEnumerable<string>? message)
    {
        if (message == null)
            return;

        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError("CommonController Error {Message}", message);
        }
    }

    protected void LogError(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogError("CommonController Error {Message}", message);
        }
    }

    protected void LogWarning(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogWarning("CommonController Warning {Message}", message);
        }
    }

    protected void LogWarning(string message, params object?[] args)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogWarning("CommonController Warning {Message}", [..(object[])[message], ..args]);
        }
    }

    protected void LogInformation(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        using (logger.BeginScope(new Dictionary<string, object> { ["RefererUrl"] = contextService.RefererUrl() }))
        {
            logger.LogInformation("CommonController Information {Message}", message);
        }
    }

    #endregion Log
}
