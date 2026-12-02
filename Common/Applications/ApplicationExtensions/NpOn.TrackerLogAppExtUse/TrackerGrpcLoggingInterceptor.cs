using System.Diagnostics;
using System.Security.Claims;
using Common.Extensions.NpOn.CommonMode;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// gRPC client and server interceptor capturing method, duration_ms, gRPC StatusCode,
/// and Error/Warning/Normal classification, publishing fire-and-forget to TrackerService.
/// Self-excludes TrackerLogProtoService calls to prevent recursive telemetry loops.
/// </summary>
public sealed class TrackerGrpcLoggingInterceptor : Interceptor
{
    private readonly ITrackerLogPublisher _publisher;
    private readonly ILogger<TrackerGrpcLoggingInterceptor> _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly TrackerPipelineOptions _options;

    public TrackerGrpcLoggingInterceptor(
        ITrackerLogPublisher publisher,
        ILogger<TrackerGrpcLoggingInterceptor> logger,
        IHttpContextAccessor? httpContextAccessor = null,
        TrackerPipelineOptions? options = null)
    {
        _publisher = publisher;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method.FullName))
        {
            return continuation(request, context);
        }

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(request, context);

        var observedResponse = ObserveClientUnaryAsync(
            context.Method.FullName,
            startTimestamp,
            eventDateUnixMs,
            call.ResponseAsync);

        return new AsyncUnaryCall<TResponse>(
            observedResponse,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            call.Dispose);
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        BlockingUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method.FullName))
        {
            return continuation(request, context);
        }

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = continuation(request, context);
            PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.OK,
                null,
                null);
            return response;
        }
        catch (RpcException rpcEx)
        {
            PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                rpcEx.StatusCode,
                rpcEx,
                null);
            throw;
        }
        catch (Exception ex)
        {
            PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                null);
            throw;
        }
    }

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method))
        {
            return await continuation(request, context).ConfigureAwait(false);
        }

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = await continuation(request, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.OK,
                null,
                context);
            return response;
        }
        catch (RpcException rpcEx)
        {
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                startTimestamp,
                eventDateUnixMs,
                rpcEx.StatusCode,
                rpcEx,
                context);
            throw;
        }
        catch (Exception ex)
        {
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    private async Task<TResponse> ObserveClientUnaryAsync<TResponse>(
        string fullMethod,
        long startTimestamp,
        long eventDateUnixMs,
        Task<TResponse> responseTask)
    {
        try
        {
            var response = await responseTask.ConfigureAwait(false);
            PublishGrpcRecordSafe(
                fullMethod,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.OK,
                null,
                null);
            return response;
        }
        catch (RpcException rpcEx)
        {
            PublishGrpcRecordSafe(
                fullMethod,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                rpcEx.StatusCode,
                rpcEx,
                null);
            throw;
        }
        catch (Exception ex)
        {
            PublishGrpcRecordSafe(
                fullMethod,
                ETrackerPipelineCategory.GrpcOutbound,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                null);
            throw;
        }
    }

    private void PublishGrpcRecordSafe(
        string fullMethod,
        ETrackerPipelineCategory category,
        long startTimestamp,
        long eventDateUnixMs,
        StatusCode grpcStatusCode,
        Exception? exception,
        ServerCallContext? serverContext)
    {
        try
        {
            double durationMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            var (severity, level, isSuccess, hasWarning, logTypes) = ClassifyGrpcOutcome(
                grpcStatusCode,
                durationMs,
                exception,
                _options.SlowGrpcWarningThresholdMs);

            var httpContext = _httpContextAccessor?.HttpContext;
            string traceId = ResolveTraceId(httpContext);
            string correlationId = ResolveCorrelationId(httpContext, traceId);
            string accountId = ResolveAccountId(httpContext);
            string clientIp = serverContext?.Peer ?? ResolveClientIp(httpContext);

            string errorCode = exception == null && grpcStatusCode == StatusCode.OK
                ? string.Empty
                : grpcStatusCode.ToString();

            string errorMessage = exception switch
            {
                RpcException rpcEx => SensitiveDataMasker.Truncate(
                    $"{rpcEx.StatusCode}: {rpcEx.Status.Detail}",
                    TrackerPipelineConstants.MaxErrorMessageLength),
                not null => SensitiveDataMasker.Truncate(
                    exception.ToString(),
                    TrackerPipelineConstants.MaxErrorMessageLength),
                _ => string.Empty
            };

            var record = new TrackerTelemetryRecord
            {
                EventDateUnixMs = eventDateUnixMs,
                Level = level,
                Source = nameof(TrackerGrpcLoggingInterceptor),
                Message = $"gRPC {fullMethod} -> {grpcStatusCode} ({durationMs:F2} ms)",
                TrackerLogTypes = logTypes,
                Attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["rpc.system"] = "grpc",
                    ["rpc.method"] = fullMethod,
                    ["rpc.grpc.status_code"] = ((int)grpcStatusCode).ToString()
                },
                TraceId = traceId,
                CorrelationId = correlationId,
                ServiceName = _options.ServiceName,
                ActionName = fullMethod,
                Category = category,
                SeverityBucket = severity,
                IsSuccess = isSuccess,
                HasWarning = hasWarning,
                StatusCode = (int)grpcStatusCode,
                DurationMs = durationMs,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage,
                ClientIp = clientIp,
                AccountId = accountId,
                ProcessUid = Activity.Current?.SpanId.ToString() ?? string.Empty
            };

            _publisher.TryPublish(record);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Suppressed telemetry publishing error in TrackerGrpcLoggingInterceptor.");
        }
    }

    private static (
        ETrackerPipelineSeverity Severity,
        ETrackerPipelineLogLevel Level,
        bool IsSuccess,
        bool HasWarning,
        ETrackerPipelineLogType[] LogTypes) ClassifyGrpcOutcome(
        StatusCode statusCode,
        double durationMs,
        Exception? exception,
        double slowThresholdMs)
    {
        if (statusCode == StatusCode.OK && exception == null)
        {
            if (durationMs >= slowThresholdMs)
            {
                return (
                    ETrackerPipelineSeverity.Warning,
                    ETrackerPipelineLogLevel.Warning,
                    true,
                    true,
                    [ETrackerPipelineLogType.EventLog, ETrackerPipelineLogType.TraceLog]);
            }

            return (
                ETrackerPipelineSeverity.Normal,
                ETrackerPipelineLogLevel.Information,
                true,
                false,
                [ETrackerPipelineLogType.TraceLog]);
        }

        if (statusCode is StatusCode.Cancelled
            or StatusCode.InvalidArgument
            or StatusCode.NotFound
            or StatusCode.AlreadyExists
            or StatusCode.PermissionDenied
            or StatusCode.Unauthenticated)
        {
            return (
                ETrackerPipelineSeverity.Warning,
                ETrackerPipelineLogLevel.Warning,
                false,
                true,
                [ETrackerPipelineLogType.EventLog, ETrackerPipelineLogType.TraceLog]);
        }

        return (
            ETrackerPipelineSeverity.Error,
            ETrackerPipelineLogLevel.Error,
            false,
            false,
            [ETrackerPipelineLogType.ErrorLog, ETrackerPipelineLogType.TraceLog]);
    }

    private static bool ShouldIgnoreMethod(string? fullMethodName) =>
        !string.IsNullOrEmpty(fullMethodName) &&
        fullMethodName.Contains(TrackerPipelineConstants.TrackerLogServiceMarker, StringComparison.OrdinalIgnoreCase);

    private static string ResolveTraceId(HttpContext? httpContext)
    {
        var activity = Activity.Current;
        if (activity != null && activity.TraceId != default)
        {
            return activity.TraceId.ToString();
        }

        if (httpContext != null &&
            httpContext.Request.Headers.TryGetValue(TrackerPipelineConstants.TraceIdHeader, out var values))
        {
            string? header = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(header))
            {
                return header.Trim();
            }
        }

        return !string.IsNullOrWhiteSpace(httpContext?.TraceIdentifier)
            ? httpContext.TraceIdentifier
            : IndexerMode.CreateHexGuidString();
    }

    private static string ResolveCorrelationId(HttpContext? httpContext, string fallbackTraceId)
    {
        if (httpContext != null &&
            httpContext.Request.Headers.TryGetValue(TrackerPipelineConstants.CorrelationIdHeader, out var values))
        {
            string? header = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(header))
            {
                return header.Trim();
            }
        }

        return fallbackTraceId;
    }

    private static string ResolveAccountId(HttpContext? httpContext)
    {
        var user = httpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return string.Empty;
        }

        return user.FindFirst(TrackerPipelineConstants.JwtSidClaim)?.Value
               ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
               ?? string.Empty;
    }

    private static string ResolveClientIp(HttpContext? httpContext)
    {
        string? ip = httpContext?.Connection.RemoteIpAddress?.ToString();
        if (string.Equals(ip, TrackerPipelineConstants.LoopbackIpv6, StringComparison.OrdinalIgnoreCase))
        {
            return TrackerPipelineConstants.LocalhostIpv4;
        }

        return ip ?? string.Empty;
    }
}
