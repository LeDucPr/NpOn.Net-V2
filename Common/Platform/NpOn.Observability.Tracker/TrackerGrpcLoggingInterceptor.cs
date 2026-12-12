using System.Diagnostics;
using System.Security.Claims;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Singleton-safe gRPC client and server interceptor capturing method, target_service, target_endpoint,
/// span_id, parent_span_id, duration_ms, gRPC StatusCode, and Error/Warning/Normal classification across
/// unary and streaming calls. Propagates W3C traceparent (with child span), X-Trace-Id, X-Correlation-Id,
/// X-Account-Id, and X-Process-Uid across service hops, and self-excludes ITrackerLogService/TrackerLogService calls
/// to prevent recursive telemetry loops.
/// </summary>
public sealed class TrackerGrpcLoggingInterceptor : Interceptor
{
    private readonly ITrackerLogPublisher _publisher;
    private readonly ILogger<TrackerGrpcLoggingInterceptor> _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly TrackerPipelineOptions _options;
    private readonly TrackerClientMetrics? _metrics;
    private readonly string? _boundTargetEndpoint;

    public TrackerGrpcLoggingInterceptor(
        ITrackerLogPublisher publisher,
        ILogger<TrackerGrpcLoggingInterceptor> logger,
        IHttpContextAccessor? httpContextAccessor = null,
        TrackerPipelineOptions? options = null,
        TrackerClientMetrics? metrics = null)
        : this(publisher, logger, httpContextAccessor, options, metrics, boundTargetEndpoint: null)
    {
    }

    private TrackerGrpcLoggingInterceptor(
        ITrackerLogPublisher publisher,
        ILogger<TrackerGrpcLoggingInterceptor> logger,
        IHttpContextAccessor? httpContextAccessor,
        TrackerPipelineOptions? options,
        TrackerClientMetrics? metrics,
        string? boundTargetEndpoint)
    {
        _publisher = publisher;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
        _metrics = metrics;
        _boundTargetEndpoint = string.IsNullOrWhiteSpace(boundTargetEndpoint)
            ? null
            : boundTargetEndpoint.Trim().TrimEnd('/');
    }

    /// <summary>
    /// Creates a lightweight target-bound client interceptor sharing the same singleton dependencies
    /// while pinning the gRPC client's configured target address for outbound endpoint telemetry.
    /// </summary>
    public TrackerGrpcLoggingInterceptor ForOutboundTarget(string? targetEndpoint)
    {
        if (string.IsNullOrWhiteSpace(targetEndpoint))
            return this;

        return new TrackerGrpcLoggingInterceptor(
            _publisher,
            _logger,
            _httpContextAccessor,
            _options,
            _metrics,
            targetEndpoint);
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

        var enrichedContext = InjectOutboundCorrelationHeaders(
            context,
            out string traceId,
            out string outboundSpanId,
            out string parentSpanId,
            out string correlationId,
            out string accountId);
        ResolveOutboundTarget(context.Host, context.Method.ServiceName, context.Method.FullName, out string targetService, out string targetEndpoint);

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(request, enrichedContext);

        var observedResponse = ObserveClientUnaryAsync(
            context.Method.FullName,
            traceId,
            outboundSpanId,
            parentSpanId,
            correlationId,
            accountId,
            targetService,
            targetEndpoint,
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

        var enrichedContext = InjectOutboundCorrelationHeaders(
            context,
            out string traceId,
            out string outboundSpanId,
            out string parentSpanId,
            out string correlationId,
            out string accountId);
        ResolveOutboundTarget(context.Host, context.Method.ServiceName, context.Method.FullName, out string targetService, out string targetEndpoint);

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = continuation(request, enrichedContext);
            PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                traceId,
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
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
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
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
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                null);
            throw;
        }
    }

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncClientStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method.FullName))
        {
            return continuation(context);
        }

        var enrichedContext = InjectOutboundCorrelationHeaders(
            context,
            out string traceId,
            out string outboundSpanId,
            out string parentSpanId,
            out string correlationId,
            out string accountId);
        ResolveOutboundTarget(context.Host, context.Method.ServiceName, context.Method.FullName, out string targetService, out string targetEndpoint);

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(enrichedContext);

        var observedResponse = ObserveClientUnaryAsync(
            context.Method.FullName,
            traceId,
            outboundSpanId,
            parentSpanId,
            correlationId,
            accountId,
            targetService,
            targetEndpoint,
            startTimestamp,
            eventDateUnixMs,
            call.ResponseAsync);

        return new AsyncClientStreamingCall<TRequest, TResponse>(
            call.RequestStream,
            observedResponse,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            call.Dispose);
    }

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncServerStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method.FullName))
        {
            return continuation(request, context);
        }

        var enrichedContext = InjectOutboundCorrelationHeaders(
            context,
            out string traceId,
            out string outboundSpanId,
            out string parentSpanId,
            out string correlationId,
            out string accountId);
        ResolveOutboundTarget(context.Host, context.Method.ServiceName, context.Method.FullName, out string targetService, out string targetEndpoint);

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(request, enrichedContext);

        var observedStream = new TelemetryClientStreamReader<TResponse>(
            call.ResponseStream,
            (status, ex) => PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                traceId,
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
                startTimestamp,
                eventDateUnixMs,
                status,
                ex,
                null));

        return new AsyncServerStreamingCall<TResponse>(
            observedStream,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            call.Dispose);
    }

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncDuplexStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method.FullName))
        {
            return continuation(context);
        }

        var enrichedContext = InjectOutboundCorrelationHeaders(
            context,
            out string traceId,
            out string outboundSpanId,
            out string parentSpanId,
            out string correlationId,
            out string accountId);
        ResolveOutboundTarget(context.Host, context.Method.ServiceName, context.Method.FullName, out string targetService, out string targetEndpoint);

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var call = continuation(enrichedContext);

        var observedStream = new TelemetryClientStreamReader<TResponse>(
            call.ResponseStream,
            (status, ex) => PublishGrpcRecordSafe(
                context.Method.FullName,
                ETrackerPipelineCategory.GrpcOutbound,
                traceId,
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
                startTimestamp,
                eventDateUnixMs,
                status,
                ex,
                null));

        return new AsyncDuplexStreamingCall<TRequest, TResponse>(
            call.RequestStream,
            observedStream,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            call.Dispose);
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

        using var traceScope = BeginInboundServerScope(context, out string traceId, out string spanId, out string parentSpanId, out string correlationId, out string accountId);
        string inboundEndpoint = ResolveInboundEndpoint(context);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = await continuation(request, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    public override async Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        ServerCallContext context,
        ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method))
        {
            return await continuation(requestStream, context).ConfigureAwait(false);
        }

        using var traceScope = BeginInboundServerScope(context, out string traceId, out string spanId, out string parentSpanId, out string correlationId, out string accountId);
        string inboundEndpoint = ResolveInboundEndpoint(context);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            var response = await continuation(requestStream, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method))
        {
            await continuation(request, responseStream, context).ConfigureAwait(false);
            return;
        }

        using var traceScope = BeginInboundServerScope(context, out string traceId, out string spanId, out string parentSpanId, out string correlationId, out string accountId);
        string inboundEndpoint = ResolveInboundEndpoint(context);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            await continuation(request, responseStream, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.OK,
                null,
                context);
        }
        catch (RpcException rpcEx)
        {
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    public override async Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        if (!_options.Enabled || ShouldIgnoreMethod(context.Method))
        {
            await continuation(requestStream, responseStream, context).ConfigureAwait(false);
            return;
        }

        using var traceScope = BeginInboundServerScope(context, out string traceId, out string spanId, out string parentSpanId, out string correlationId, out string accountId);
        string inboundEndpoint = ResolveInboundEndpoint(context);
        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        try
        {
            await continuation(requestStream, responseStream, context).ConfigureAwait(false);
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.OK,
                null,
                context);
        }
        catch (RpcException rpcEx)
        {
            PublishGrpcRecordSafe(
                context.Method,
                ETrackerPipelineCategory.GrpcInbound,
                traceId,
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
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
                spanId,
                parentSpanId,
                correlationId,
                accountId,
                _options.ServiceName,
                inboundEndpoint,
                startTimestamp,
                eventDateUnixMs,
                StatusCode.Internal,
                ex,
                context);
            throw;
        }
    }

    private IDisposable BeginInboundServerScope(
        ServerCallContext context,
        out string traceId,
        out string spanId,
        out string parentSpanId,
        out string correlationId,
        out string accountId)
    {
        string? incomingTraceparent = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.TraceparentHeader);
        string? incomingTraceId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.TraceIdHeader);
        string? incomingCorrelationId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.CorrelationIdHeader)
                                        ?? GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.RequestIdHeader);
        string? incomingAccountId = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.AccountIdHeader);
        string? incomingProcessUid = GetMetadataValue(context.RequestHeaders, TrackerPipelineConstants.ProcessUidHeader);

        var scope = TraceContext.BeginScope(
            traceparent: incomingTraceparent,
            explicitTraceId: incomingTraceId,
            explicitCorrelationId: incomingCorrelationId,
            accountId: incomingAccountId,
            clientIp: context.Peer,
            processUid: incomingProcessUid,
            correlationPrefix: _options.CorrelationPrefix);

        traceId = TraceContext.CurrentTraceId;
        spanId = TraceContext.CurrentSpanId;
        parentSpanId = TraceContext.CurrentParentSpanId;
        correlationId = TraceContext.CurrentCorrelationId;
        accountId = TraceContext.CurrentAccountId;
        return scope;
    }

    private ClientInterceptorContext<TRequest, TResponse> InjectOutboundCorrelationHeaders<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        out string traceId,
        out string outboundSpanId,
        out string parentSpanId,
        out string correlationId,
        out string accountId)
        where TRequest : class
        where TResponse : class
    {
        var httpContext = _httpContextAccessor?.HttpContext;
        traceId = ResolveTraceId(httpContext);
        parentSpanId = TraceContext.CurrentSpanId;
        outboundSpanId = TraceContext.GenerateSpanId();
        correlationId = ResolveCorrelationId(httpContext, traceId);
        accountId = ResolveAccountId(httpContext);

        var headers = new Metadata();
        if (context.Options.Headers != null)
        {
            foreach (var entry in context.Options.Headers)
                headers.Add(entry);
        }

        UpsertLowercase(headers, TrackerPipelineConstants.TraceparentHeader, TraceContext.FormatTraceparent(traceId, outboundSpanId));
        UpsertLowercase(headers, TrackerPipelineConstants.TraceIdHeader.ToLowerInvariant(), traceId);
        UpsertLowercase(headers, TrackerPipelineConstants.CorrelationIdHeader.ToLowerInvariant(), correlationId);
        if (!string.IsNullOrWhiteSpace(accountId))
            UpsertLowercase(headers, TrackerPipelineConstants.AccountIdHeader.ToLowerInvariant(), accountId);
        if (!string.IsNullOrWhiteSpace(TraceContext.CurrentProcessUid))
            UpsertLowercase(headers, TrackerPipelineConstants.ProcessUidHeader.ToLowerInvariant(), TraceContext.CurrentProcessUid);

        var newOptions = context.Options.WithHeaders(headers);
        return new ClientInterceptorContext<TRequest, TResponse>(context.Method, context.Host, newOptions);
    }

    private void ResolveOutboundTarget(
        string? contextHost,
        string? rpcServiceName,
        string fullMethod,
        out string targetService,
        out string targetEndpoint)
    {
        string baseHost = !string.IsNullOrWhiteSpace(_boundTargetEndpoint)
            ? _boundTargetEndpoint!
            : (string.IsNullOrWhiteSpace(contextHost) ? string.Empty : contextHost.Trim().TrimEnd('/'));

        string normalizedMethod = fullMethod.StartsWith('/') ? fullMethod : "/" + fullMethod;
        targetEndpoint = string.IsNullOrEmpty(baseHost)
            ? normalizedMethod
            : $"{baseHost}{normalizedMethod}";

        targetService = InferTargetServiceName(baseHost, rpcServiceName);
    }

    private static string ResolveInboundEndpoint(ServerCallContext context)
    {
        string method = context.Method.StartsWith('/') ? context.Method : "/" + context.Method;
        return string.IsNullOrWhiteSpace(context.Host)
            ? method
            : $"grpc://{context.Host.Trim().TrimEnd('/')}{method}";
    }

    private static string InferTargetServiceName(string baseHost, string? rpcServiceName)
    {
        string hostPart = baseHost;
        if (Uri.TryCreate(baseHost, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            hostPart = uri.Host;
        }

        string probe = $"{hostPart} {rpcServiceName}";
        if (probe.Contains("account", StringComparison.OrdinalIgnoreCase))
            return "AccountService";
        if (probe.Contains("query", StringComparison.OrdinalIgnoreCase)
            || probe.Contains("fldmaster", StringComparison.OrdinalIgnoreCase)
            || probe.Contains("general", StringComparison.OrdinalIgnoreCase))
            return "QueryService";
        if (probe.Contains("tracker", StringComparison.OrdinalIgnoreCase))
            return "TrackerService";
        if (probe.Contains("sso", StringComparison.OrdinalIgnoreCase))
            return "SSO";

        if (!string.IsNullOrWhiteSpace(hostPart))
        {
            int dotIdx = hostPart.IndexOf('.');
            return dotIdx > 0 ? hostPart[..dotIdx] : hostPart;
        }

        if (!string.IsNullOrWhiteSpace(rpcServiceName))
        {
            int lastDot = rpcServiceName.LastIndexOf('.');
            return lastDot >= 0 && lastDot + 1 < rpcServiceName.Length
                ? rpcServiceName[(lastDot + 1)..]
                : rpcServiceName;
        }

        return string.Empty;
    }

    private async Task<TResponse> ObserveClientUnaryAsync<TResponse>(
        string fullMethod,
        string traceId,
        string outboundSpanId,
        string parentSpanId,
        string correlationId,
        string accountId,
        string targetService,
        string targetEndpoint,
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
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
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
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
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
                outboundSpanId,
                parentSpanId,
                correlationId,
                accountId,
                targetService,
                targetEndpoint,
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
        string spanId,
        string parentSpanId,
        string correlationId,
        string accountId,
        string targetService,
        string targetEndpoint,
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

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["rpc.system"] = "grpc",
                ["rpc.method"] = fullMethod,
                ["rpc.grpc.status_code"] = ((int)grpcStatusCode).ToString(),
                ["trace.span_id"] = spanId
            };
            if (!string.IsNullOrEmpty(parentSpanId))
                attributes["trace.parent_span_id"] = parentSpanId;
            if (!string.IsNullOrEmpty(targetService))
                attributes["peer.service"] = targetService;
            if (!string.IsNullOrEmpty(targetEndpoint))
                attributes["server.address"] = SensitiveDataMasker.Truncate(targetEndpoint, TrackerPipelineConstants.MaxAttributeValueLength);

            string directionMessage = category == ETrackerPipelineCategory.GrpcOutbound
                ? $"gRPC OUT {fullMethod} -> {targetService} ({targetEndpoint}) -> {grpcStatusCode} ({durationMs:F2} ms)"
                : $"gRPC IN {fullMethod} <- {clientIp} -> {grpcStatusCode} ({durationMs:F2} ms)";

            var record = new TrackerTelemetryRecord
            {
                EventDateUnixMs = eventDateUnixMs,
                Level = level,
                Source = nameof(TrackerGrpcLoggingInterceptor),
                Message = directionMessage,
                TrackerLogTypes = logTypes,
                Attributes = attributes,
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
                ProcessUid = TraceContext.CurrentProcessUid,
                SpanId = spanId,
                ParentSpanId = parentSpanId,
                TargetService = targetService,
                TargetEndpoint = targetEndpoint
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

    private sealed class TelemetryClientStreamReader<T>(
        IAsyncStreamReader<T> inner,
        Action<StatusCode, Exception?> onCompleted) : IAsyncStreamReader<T>
    {
        private int _completed;

        public T Current => inner.Current;

        public async Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            try
            {
                bool hasNext = await inner.MoveNext(cancellationToken).ConfigureAwait(false);
                if (!hasNext && Interlocked.Exchange(ref _completed, 1) == 0)
                {
                    onCompleted(StatusCode.OK, null);
                }
                return hasNext;
            }
            catch (RpcException rpcEx)
            {
                if (Interlocked.Exchange(ref _completed, 1) == 0)
                {
                    onCompleted(rpcEx.StatusCode, rpcEx);
                }
                throw;
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref _completed, 1) == 0)
                {
                    onCompleted(StatusCode.Internal, ex);
                }
                throw;
            }
        }
    }
}
