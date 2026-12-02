using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Gateway HTTP logging middleware that captures request metadata, masked payloads, latency,
/// client IP, account ID, severity classification, and exceptions, publishing fire-and-forget.
/// </summary>
public sealed class TrackerGatewayLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ITrackerLogPublisher _publisher;
    private readonly ILogger<TrackerGatewayLoggingMiddleware> _logger;
    private readonly TrackerPipelineOptions _options;

    public TrackerGatewayLoggingMiddleware(
        RequestDelegate next,
        ITrackerLogPublisher publisher,
        ILogger<TrackerGatewayLoggingMiddleware> logger,
        TrackerPipelineOptions? options = null)
    {
        _next = next;
        _publisher = publisher;
        _logger = logger;
        _options = options ?? TrackerPipelineOptions.FromConfiguration();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled)
        {
            await _next(context);
            return;
        }

        long startTimestamp = Stopwatch.GetTimestamp();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string traceId = ResolveTraceId(context);
        string correlationId = ResolveCorrelationId(context, traceId);
        string processUid = ResolveProcessUid(context);
        string inputPayload = _options.CapturePayload
            ? await CaptureMaskedInputPayloadAsync(context).ConfigureAwait(false)
            : string.Empty;

        Exception? caughtException = null;
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            caughtException = ex;
            throw;
        }
        finally
        {
            PublishTelemetrySafe(
                context,
                startTimestamp,
                eventDateUnixMs,
                traceId,
                correlationId,
                processUid,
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
        string inputPayload,
        Exception? caughtException)
    {
        try
        {
            double durationMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            int statusCode = context.Response.StatusCode;
            if (caughtException != null && statusCode < TrackerPipelineConstants.HttpServerErrorMinStatusCode)
            {
                statusCode = StatusCodes.Status500InternalServerError;
            }

            var (severity, level, isSuccess, hasWarning, logTypes) = ClassifyOutcome(
                statusCode,
                durationMs,
                caughtException,
                _options.SlowRequestWarningThresholdMs);

            string method = context.Request.Method;
            string path = context.Request.Path.Value ?? "/";
            string clientIp = ResolveClientIp(context);
            string accountId = ResolveAccountId(context);
            string errorCode = ResolveErrorCode(statusCode, caughtException);
            string errorMessage = caughtException != null
                ? SensitiveDataMasker.Truncate(caughtException.ToString(), TrackerPipelineConstants.MaxErrorMessageLength)
                : string.Empty;

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["http.method"] = method,
                ["http.path"] = path,
                ["http.scheme"] = context.Request.Scheme
            };

            string? userAgent = context.Request.Headers.UserAgent.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                attributes["http.user_agent"] = SensitiveDataMasker.Truncate(
                    userAgent,
                    TrackerPipelineConstants.MaxAttributeValueLength);
            }

            string outputSummary = SensitiveDataMasker.Truncate(
                $"Status={statusCode}; ContentType={context.Response.ContentType ?? string.Empty}; ContentLength={context.Response.ContentLength?.ToString() ?? string.Empty}",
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
                ProcessUid = processUid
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
        double slowThresholdMs)
    {
        if (caughtException != null || statusCode >= TrackerPipelineConstants.HttpServerErrorMinStatusCode)
        {
            return (
                ETrackerPipelineSeverity.Error,
                ETrackerPipelineLogLevel.Error,
                false,
                false,
                [ETrackerPipelineLogType.ErrorLog, ETrackerPipelineLogType.TraceLog]);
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
                context.Request.EnableBuffering();
                using var reader = new StreamReader(
                    context.Request.Body,
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: false,
                    bufferSize: TrackerPipelineConstants.MaxCaptureBodyChars,
                    leaveOpen: true);

                char[] buffer = new char[TrackerPipelineConstants.MaxCaptureBodyChars];
                int readCount = await reader.ReadBlockAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (context.Request.Body.CanSeek)
                {
                    context.Request.Body.Position = 0;
                }

                if (readCount > 0)
                {
                    string rawBody = new(buffer, 0, readCount);
                    maskedBody = SensitiveDataMasker.MaskPayload(rawBody, context.Request.ContentType);
                }
            }

            if (string.IsNullOrEmpty(maskedQuery))
            {
                return maskedBody;
            }

            if (string.IsNullOrEmpty(maskedBody))
            {
                return maskedQuery;
            }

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

        if (request.ContentLength is 0)
        {
            return false;
        }

        string? contentType = request.ContentType;
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        return contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase) ||
               contentType.Contains("application/problem+json", StringComparison.OrdinalIgnoreCase) ||
               contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
               contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveTraceId(HttpContext context)
    {
        var activity = Activity.Current;
        if (activity != null && activity.TraceId != default)
        {
            return activity.TraceId.ToString();
        }

        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.TraceIdHeader, out var headerValues))
        {
            string? traceHeader = headerValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(traceHeader))
            {
                return traceHeader.Trim();
            }
        }

        return !string.IsNullOrWhiteSpace(context.TraceIdentifier)
            ? context.TraceIdentifier
            : IndexerMode.CreateHexGuidString();
    }

    private static string ResolveCorrelationId(HttpContext context, string fallbackTraceId)
    {
        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.CorrelationIdHeader, out var corrValues))
        {
            string? corr = corrValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(corr))
            {
                return corr.Trim();
            }
        }

        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.RequestIdHeader, out var reqValues))
        {
            string? reqId = reqValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(reqId))
            {
                return reqId.Trim();
            }
        }

        return fallbackTraceId;
    }

    private static string ResolveProcessUid(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.ProcessUidHeader, out var uidValues))
        {
            string? uid = uidValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(uid))
            {
                return uid.Trim();
            }
        }

        return Activity.Current?.SpanId.ToString() ?? string.Empty;
    }

    private static string ResolveClientIp(HttpContext context)
    {
        string? ip = null;

        if (context.Request.Headers.TryGetValue(TrackerPipelineConstants.ForwardedForHeader, out var xffValues))
        {
            string? rawXff = xffValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(rawXff))
            {
                int commaIdx = rawXff.IndexOf(',');
                ip = (commaIdx >= 0 ? rawXff[..commaIdx] : rawXff).Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(ip) &&
            context.Items.TryGetValue(DefaultHeaderConstant.RawRemoteIpContextItemKey, out var rawIpObj) &&
            rawIpObj != null)
        {
            ip = rawIpObj.ToString();
        }

        if (string.IsNullOrWhiteSpace(ip))
        {
            ip = context.Connection.RemoteIpAddress?.ToString();
        }

        if (string.Equals(ip, TrackerPipelineConstants.LoopbackIpv6, StringComparison.OrdinalIgnoreCase))
        {
            return TrackerPipelineConstants.LocalhostIpv4;
        }

        return ip ?? string.Empty;
    }

    private static string ResolveAccountId(HttpContext context)
    {
        ClaimsPrincipal? user = context.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return string.Empty;
        }

        return user.FindFirst(TrackerPipelineConstants.JwtSidClaim)?.Value
               ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
               ?? user.FindFirst(TrackerPipelineConstants.JwtSubClaim)?.Value
               ?? string.Empty;
    }

    private static string ResolveErrorCode(int statusCode, Exception? caughtException)
    {
        if (caughtException != null)
        {
            return caughtException.GetType().Name;
        }

        return statusCode >= TrackerPipelineConstants.HttpClientErrorMinStatusCode
            ? $"HTTP_{statusCode}"
            : string.Empty;
    }
}
