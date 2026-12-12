using System.Buffers;
using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Gateway HTTP logging middleware with strict Singleton-only constructor DI (zero Captive Dependencies).
/// Establishes per-request AsyncLocal TraceContext, emits X-Trace-Id &amp; X-Correlation-Id response headers,
/// captures masked request payloads, classifies WebSocket 101 &amp; slow requests, and publishes fire-and-forget.
/// </summary>
public sealed class TrackerGatewayLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ITrackerLogPublisher _publisher;
    private readonly ILogger<TrackerGatewayLoggingMiddleware> _logger;
    private readonly TrackerPipelineOptions _options;
    private readonly TrackerClientMetrics? _metrics;

    public TrackerGatewayLoggingMiddleware(
        RequestDelegate next,
        ITrackerLogPublisher publisher,
        ILogger<TrackerGatewayLoggingMiddleware> logger,
        TrackerPipelineOptions? options = null,
        TrackerClientMetrics? metrics = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(logger);
        _next = next;
        _publisher = publisher;
        _logger = logger;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
        _metrics = metrics;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (context.Request.Path.StartsWithSegments("/metrics", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        string? incomingTraceparent = context.Request.Headers[TrackerPipelineConstants.TraceparentHeader].FirstOrDefault();
        string? explicitTraceId = context.Request.Headers[TrackerPipelineConstants.TraceIdHeader].FirstOrDefault();
        string? explicitCorrelationId = context.Request.Headers[TrackerPipelineConstants.CorrelationIdHeader].FirstOrDefault()
                                        ?? context.Request.Headers[TrackerPipelineConstants.RequestIdHeader].FirstOrDefault();
        string clientIp = ResolveClientIp(context);
        string processUid = ResolveProcessUid(context);

        using var traceScope = TraceContext.BeginScope(
            traceparent: incomingTraceparent,
            explicitTraceId: explicitTraceId,
            explicitCorrelationId: explicitCorrelationId,
            accountId: ResolveAccountId(context),
            clientIp: clientIp,
            processUid: processUid,
            correlationPrefix: _options.CorrelationPrefix);

        string traceId = TraceContext.CurrentTraceId;
        string correlationId = TraceContext.CurrentCorrelationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TrackerPipelineConstants.TraceIdHeader] = traceId;
            context.Response.Headers[TrackerPipelineConstants.CorrelationIdHeader] = correlationId;
            return Task.CompletedTask;
        });

        string inputPayload = _options.CapturePayload
            ? await CaptureMaskedInputPayloadAsync(context).ConfigureAwait(false)
            : string.Empty;

        Exception? caughtException = null;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            caughtException = ex;
            throw;
        }
        finally
        {
            string finalAccountId = ResolveAccountId(context);
            if (!string.IsNullOrWhiteSpace(finalAccountId))
                TraceContext.SetAccountId(finalAccountId);

            PublishTelemetrySafe(
                context,
                startTimestamp,
                eventDateUnixMs,
                traceId,
                correlationId,
                processUid,
                clientIp,
                finalAccountId,
                inputPayload,
                caughtException);
        }
    }

    private void PublishTelemetrySafe(
        HttpContext context,
        long startTimestamp,
        long eventDateUnixMs,
        string traceId,
        string correlationId,
        string processUid,
        string clientIp,
        string accountId,
        string inputPayload,
        Exception? caughtException)
    {
        try
        {
            double durationMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            int statusCode = context.Response.StatusCode;
            bool hasSystemError = TraceContext.HasSystemError;

            if (caughtException != null && statusCode < TrackerPipelineConstants.HttpServerErrorMinStatusCode)
            {
                statusCode = StatusCodes.Status500InternalServerError;
            }

            var (severity, level, isSuccess, hasWarning, logTypes) = ClassifyOutcome(
                statusCode,
                durationMs,
                caughtException,
                hasSystemError,
                _options.SlowRequestWarningThresholdMs);

            _metrics?.TrackRequest(isGrpc: false, severity, durationMs);

            string method = context.Request.Method;
            string path = context.Request.Path.Value ?? "/";
            string errorCode = ResolveErrorCode(statusCode, caughtException, hasSystemError);
            string errorMessage = caughtException != null
                ? SensitiveDataMasker.MaskPayload(caughtException.ToString(), null, TrackerPipelineConstants.MaxErrorMessageLength)
                : (hasSystemError
                    ? SensitiveDataMasker.MaskPayload(TraceContext.LastSystemErrorMessage, null, TrackerPipelineConstants.MaxErrorMessageLength)
                    : string.Empty);

            string spanId = TraceContext.CurrentSpanId;
            string parentSpanId = TraceContext.CurrentParentSpanId;
            string requestHost = context.Request.Host.HasValue ? context.Request.Host.Value : string.Empty;
            string targetEndpoint = string.IsNullOrEmpty(requestHost)
                ? path
                : $"{context.Request.Scheme}://{requestHost}{path}";

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["http.method"] = method,
                ["http.path"] = path,
                ["http.scheme"] = context.Request.Scheme,
                ["trace.span_id"] = spanId
            };
            if (!string.IsNullOrEmpty(parentSpanId))
                attributes["trace.parent_span_id"] = parentSpanId;

            string? userAgent = context.Request.Headers.UserAgent.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                attributes["http.user_agent"] = SensitiveDataMasker.Truncate(
                    userAgent,
                    TrackerPipelineConstants.MaxAttributeValueLength);
            }

            string outputSummary = SensitiveDataMasker.Truncate(
                $"HTTP {statusCode}; ContentType={context.Response.ContentType ?? string.Empty}; ContentLength={context.Response.ContentLength?.ToString() ?? string.Empty}",
                TrackerPipelineConstants.MaxOutputSummaryLength);

            var record = new TrackerTelemetryRecord
            {
                EventDateUnixMs = eventDateUnixMs,
                Level = level,
                Source = nameof(TrackerGatewayLoggingMiddleware),
                Message = $"HTTP {method} {path} -> {statusCode} ({durationMs:F2} ms)",
                TrackerLogTypes = logTypes,
                Attributes = attributes,
                TraceId = traceId,
                CorrelationId = correlationId,
                ServiceName = _options.ServiceName,
                ActionName = $"{method} {path}",
                Category = ETrackerPipelineCategory.GatewayHttpRequest,
                SeverityBucket = severity,
                IsSuccess = isSuccess,
                HasWarning = hasWarning,
                StatusCode = statusCode,
                DurationMs = durationMs,
                QueryCode = string.Empty,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage,
                InputPayload = inputPayload,
                OutputSummary = outputSummary,
                ClientIp = clientIp,
                AccountId = accountId,
                ProcessUid = processUid,
                SpanId = spanId,
                ParentSpanId = parentSpanId,
                TargetService = _options.ServiceName,
                TargetEndpoint = targetEndpoint
            };

            _publisher.TryPublish(record);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Suppressed telemetry publishing error in TrackerGatewayLoggingMiddleware.");
        }
    }

    private static (
        ETrackerPipelineSeverity Severity,
        ETrackerPipelineLogLevel Level,
        bool IsSuccess,
        bool HasWarning,
        ETrackerPipelineLogType[] LogTypes) ClassifyOutcome(
        int statusCode,
        double durationMs,
        Exception? caughtException,
        bool hasSystemError,
        double slowThresholdMs)
    {
        if (caughtException != null || hasSystemError || statusCode >= TrackerPipelineConstants.HttpServerErrorMinStatusCode)
        {
            return (
                ETrackerPipelineSeverity.Error,
                ETrackerPipelineLogLevel.Error,
                false,
                false,
                [ETrackerPipelineLogType.ErrorLog, ETrackerPipelineLogType.TraceLog]);
        }

        if (statusCode == TrackerPipelineConstants.HttpSwitchingProtocolsStatusCode)
        {
            return (
                ETrackerPipelineSeverity.Normal,
                ETrackerPipelineLogLevel.Information,
                true,
                false,
                [ETrackerPipelineLogType.TraceLog]);
        }

        if (statusCode >= TrackerPipelineConstants.HttpClientErrorMinStatusCode || durationMs >= slowThresholdMs)
        {
            bool isSuccess = statusCode < TrackerPipelineConstants.HttpClientErrorMinStatusCode;
            return (
                ETrackerPipelineSeverity.Warning,
                ETrackerPipelineLogLevel.Warning,
                isSuccess,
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

    private static async Task<string> CaptureMaskedInputPayloadAsync(HttpContext context)
    {
        try
        {
            string maskedQuery = context.Request.QueryString.HasValue
                ? SensitiveDataMasker.MaskQueryString(context.Request.QueryString.Value)
                : string.Empty;

            string maskedBody = string.Empty;
            if (IsCapturableRequestBody(context.Request))
            {
                context.Request.EnableBuffering(bufferThreshold: TrackerPipelineConstants.MaxCaptureBodyBytes);
                using var reader = new StreamReader(
                    context.Request.Body,
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: false,
                    bufferSize: TrackerPipelineConstants.MaxCaptureBodyChars,
                    leaveOpen: true);

                char[] buffer = ArrayPool<char>.Shared.Rent(TrackerPipelineConstants.MaxCaptureBodyChars);
                try
                {
                    int readCount = await reader.ReadBlockAsync(buffer, 0, TrackerPipelineConstants.MaxCaptureBodyChars)
                        .ConfigureAwait(false);
                    if (context.Request.Body.CanSeek)
                        context.Request.Body.Position = 0;

                    if (readCount > 0)
                    {
                        string rawBody = new(buffer, 0, readCount);
                        maskedBody = SensitiveDataMasker.MaskPayload(rawBody, context.Request.ContentType);
                    }
                }
                finally
                {
                    ArrayPool<char>.Shared.Return(buffer);
                }
            }

            if (string.IsNullOrEmpty(maskedQuery))
                return maskedBody;
            if (string.IsNullOrEmpty(maskedBody))
                return maskedQuery;

            return SensitiveDataMasker.Truncate(
                $"query={maskedQuery}; body={maskedBody}",
                TrackerPipelineConstants.MaxInputPayloadLength);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsCapturableRequestBody(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) ||
            HttpMethods.IsHead(request.Method) ||
            HttpMethods.IsOptions(request.Method))
        {
            return false;
        }

        if (request.ContentLength is 0 || request.ContentLength > TrackerPipelineConstants.MaxCaptureBodyBytes)
            return false;

        string? contentType = request.ContentType;
        if (string.IsNullOrWhiteSpace(contentType))
            return false;

        return contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase) ||
               contentType.Contains("application/problem+json", StringComparison.OrdinalIgnoreCase) ||
               contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
               contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveProcessUid(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.ProcessUidHeader, out var uidValues))
        {
            string? uid = uidValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(uid))
                return uid.Trim();
        }

        return string.Empty;
    }

    private static string ResolveClientIp(HttpContext context)
    {
        string? ip = null;

        if (context.Items.TryGetValue(DefaultHeaderConstant.RawRemoteIpContextItemKey, out var rawIpObj) &&
            rawIpObj != null)
        {
            ip = rawIpObj.ToString();
        }

        if (string.IsNullOrWhiteSpace(ip) &&
            context.Request.Headers.TryGetValue(TrackerPipelineConstants.ForwardedForHeader, out var xffValues))
        {
            string? rawXff = xffValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(rawXff))
            {
                int commaIdx = rawXff.IndexOf(',');
                ip = (commaIdx >= 0 ? rawXff[..commaIdx] : rawXff).Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(ip))
            ip = context.Connection.RemoteIpAddress?.ToString();

        if (string.Equals(ip, TrackerPipelineConstants.LoopbackIpv6, StringComparison.OrdinalIgnoreCase))
            return TrackerPipelineConstants.LocalhostIpv4;

        return ip ?? string.Empty;
    }

    private static string ResolveAccountId(HttpContext context)
    {
        ClaimsPrincipal? user = context.User;
        if (user?.Identity?.IsAuthenticated != true)
            return string.Empty;

        return user.FindFirst(TrackerPipelineConstants.JwtSidClaim)?.Value
               ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
               ?? user.FindFirst(TrackerPipelineConstants.JwtSubClaim)?.Value
               ?? string.Empty;
    }

    private static string ResolveErrorCode(int statusCode, Exception? caughtException, bool hasSystemError)
    {
        if (caughtException != null)
            return caughtException.GetType().Name;
        if (hasSystemError && !string.IsNullOrWhiteSpace(TraceContext.LastSystemErrorCode))
            return TraceContext.LastSystemErrorCode;

        return statusCode >= TrackerPipelineConstants.HttpClientErrorMinStatusCode
            ? $"HTTP_{statusCode}"
            : string.Empty;
    }
}
