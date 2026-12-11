using System.Diagnostics;
using System.Security.Claims;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Singleton-safe gRPC client and server interceptor capturing method, duration_ms, gRPC StatusCode,
/// Error/Warning/Normal classification, and propagating W3C traceparent / X-Trace-Id / X-Correlation-Id / X-Account-Id
/// across service hops. Self-excludes TrackerLogProtoService calls to prevent recursive telemetry loops.
/// </summary>
public sealed class TrackerGrpcLoggingInterceptor : Interceptor
{
    private readonly ITrackerLogPublisher _publisher;
    private readonly ILogger<TrackerGrpcLoggingInterceptor> _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly TrackerPipelineOptions _options;
    private readonly TrackerClientMetrics? _metrics;

    public TrackerGrpcLoggingInterceptor(
        ITrackerLogPublisher publisher,
        ILogger<TrackerGrpcLoggingInterceptor> logger,
        IHttpContextAccessor? httpContextAccessor = null,
        TrackerPipelineOptions? options = null,
        TrackerClientMetrics? metrics = null)
    {
        _publisher = publisher;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
        _metrics = metrics;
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

        var enrichedContext = InjectOutboundCorrelationHeaders(context, out string traceId, out string correlationId, out string accountId);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(request, enrichedContext);

        var observedResponse = ObserveClientUnaryAsync(
            context.Method.FullName,
            traceId,
            correlationId,
            accountId,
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

        var enrichedContext = InjectOutboundCorrelationHeaders(context, out string traceId, out string correlationId, out string accountId);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = continuation(request, enrichedContext);
            PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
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

        string? incomingTraceparent = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.TraceparentHeader);
        string? incomingTraceId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.TraceIdHeader);
        string? incomingCorrelationId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.CorrelationIdHeader)
                                        ?? GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.RequestIdHeader);
        string? incomingAccountId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.AccountIdHeader);
        string? incomingProcessUid = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.ProcessUidHeader);

        using var traceScope = TraceContext.BeginScope(
            traceparent: incomingTraceparent,
            explicitTraceId: incomingTraceId,
            explicitCorrelationId: incomingCorrelationId,
            accountId: incomingAccountId,
            clientIp: context.Peer,
            processUid: incomingProcessUid,
            correlationPrefix: _options.CorrelationPrefix);

        string traceId = TraceContext.CurrentTraceId;
        string correlationId = TraceContext.CurrentCorrelationId;
        string accountId = TraceContext.CurrentAccountId;

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = await continuation(request, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    private ClientInterceptorContext<TRequest, TResponse> InjectOutboundCorrelationHeaders<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        out string traceId,
        out string correlationId,
        out string accountId)
        where TRequest : class
        where TResponse : class
    {
        var httpContext = _httpContextAccessor?.HttpContext;
        traceId = ResolveTraceId(httpContext);
        correlationId = ResolveCorrelationId(httpContext, traceId);
        accountId = ResolveAccountId(httpContext);

        var headers = new Metadata();
        if (context.Options.Headers != null)
        {
            foreach (var entry in context.Options.Headers)
                headers.Add(entry);
        }

        UpsertLowercase(headers, TrackerPipelineConstants.TraceparentHeader, TraceContext.FormatTraceparent(traceId));
        UpsertLowercase(headers, TrackerPipelineConstants.TraceIdHeader.ToLowerInvariant(), traceId);
        UpsertLowercase(headers, TrackerPipelineConstants.CorrelationIdHeader.ToLowerInvariant(), correlationId);
        if (!string.IsNullOrWhiteSpace(accountId))
            UpsertLowercase(headers, TrackerPipelineConstants.AccountIdHeader.ToLowerInvariant(), accountId);
        if (!string.IsNullOrWhiteSpace(TraceContext.CurrentProcessUid))
            UpsertLowercase(headers, TrackerPipelineConstants.ProcessUidHeader.ToLowerInvariant(), TraceContext.CurrentProcessUid);

        var newOptions = context.Options.WithHeaders(headers);
        return new ClientInterceptorContext<TRequest, TResponse>(context.Method, context.Host, newOptions);
    }

    private async Task<TResponse> ObserveClientUnaryAsync<TResponse>(
        string fullMethod,
        string traceId,
        string correlationId,
        string accountId,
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
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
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
                traceId,
                correlationId,
                accountId,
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
        string traceId,
        string correlationId,
        string accountId,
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

            _metrics?.TrackRequest(isGrpc: true, severity, durationMs);

            var httpContext = _httpContextAccessor?.HttpContext;
            string clientIp = serverContext?.Peer ?? ResolveClientIp(httpContext);

            string errorCode = exception == null && grpcStatusCode == StatusCode.OK
                ? string.Empty
                : grpcStatusCode.ToString();

            string errorMessage = exception switch
            {
                RpcException rpcEx => SensitiveDataMasker.MaskPayload(
                    $"{rpcEx.StatusCode}: {rpcEx.Status.Detail}",
                    null,
                    TrackerPipelineConstants.MaxErrorMessageLength),
                not null => SensitiveDataMasker.MaskPayload(
                    exception.ToString(),
                    null,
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
                    ["rpc.grpc.status_code"] = ((int)grpcStatusCode).ToString(),
                    ["trace.span_id"] = TraceContext.CurrentSpanId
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
                OutputSummary = $"gRPC {grpcStatusCode}",
                ClientIp = clientIp,
                AccountId = accountId,
                ProcessUid = TraceContext.CurrentProcessUid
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
        string ambient = TraceContext.CurrentTraceId;
        if (!string.IsNullOrWhiteSpace(ambient))
            return ambient;

        if (httpContext != null &&
            httpContext.Request.Headers.TryGetValue(TrackerPipelineConstants.TraceIdHeader, out var values))
        {
            string? header = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(header))
                return header.Trim();
        }

        return TraceContext.GenerateTraceId();
    }

    private static string ResolveCorrelationId(HttpContext? httpContext, string fallbackTraceId)
    {
        string ambient = TraceContext.CurrentCorrelationId;
        if (!string.IsNullOrWhiteSpace(ambient))
            return ambient;

        if (httpContext != null &&
            httpContext.Request.Headers.TryGetValue(TrackerPipelineConstants.CorrelationIdHeader, out var values))
        {
            string? header = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(header))
                return header.Trim();
        }

        return fallbackTraceId;
    }

    private static string ResolveAccountId(HttpContext? httpContext)
    {
        if (!string.IsNullOrWhiteSpace(TraceContext.CurrentAccountId))
            return TraceContext.CurrentAccountId;

        var user = httpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return string.Empty;

        return user.FindFirst(TrackerPipelineConstants.JwtSidClaim)?.Value
               ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
               ?? string.Empty;
    }

    private static string ResolveClientIp(HttpContext? httpContext)
    {
        if (!string.IsNullOrWhiteSpace(TraceContext.CurrentClientIp))
            return TraceContext.CurrentClientIp;

        string? ip = httpContext?.Connection.RemoteIpAddress?.ToString();
        if (string.Equals(ip, TrackerPipelineConstants.LoopbackIpv6, StringComparison.OrdinalIgnoreCase))
            return TrackerPipelineConstants.LocalhostIpv4;

        return ip ?? string.Empty;
    }

    private static string? GetMetadataValue(Metadata headers, string key)
    {
        foreach (var entry in headers)
        {
            if (string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                return entry.Value;
        }
        return null;
    }

    private static void UpsertLowercase(Metadata headers, string key, string value)
    {
        var existing = headers.Get(key);
        if (existing != null)
            headers.Remove(existing);
        headers.Add(key, value);
    }
}
