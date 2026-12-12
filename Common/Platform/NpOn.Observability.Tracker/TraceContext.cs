using System.Diagnostics;
using System.Security.Cryptography;
using Common.Extensions.NpOn.HeaderConfig;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Immutable per-async-flow correlation state stored in AsyncLocal without any process-global static sink callbacks.
/// </summary>
public sealed class TraceContextState
{
    public required string TraceId { get; init; }
    public required string SpanId { get; init; }
    public string ParentSpanId { get; init; } = string.Empty;
    public required string CorrelationId { get; init; }
    public string AccountId { get; set; } = string.Empty;
    public string ClientIp { get; set; } = string.Empty;
    public string ProcessUid { get; set; } = string.Empty;
    public bool HasSystemError { get; private set; }
    public string LastSystemErrorCode { get; private set; } = string.Empty;
    public string LastSystemErrorMessage { get; private set; } = string.Empty;

    public void MarkSystemError(string? errorCode, string? errorMessage)
    {
        HasSystemError = true;
        if (!string.IsNullOrWhiteSpace(errorCode))
            LastSystemErrorCode = errorCode;
        if (!string.IsNullOrWhiteSpace(errorMessage))
            LastSystemErrorMessage = errorMessage;
    }
}

/// <summary>
/// Pure AsyncLocal + Activity.Current correlation context for W3C TraceId, SpanId, and human-readable CorrelationId propagation.
/// </summary>
public static class TraceContext
{
    private const string CorrelationAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int CorrelationRandomLength = 6;
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);
    private static readonly AsyncLocal<TraceContextState?> AmbientState = new();

    public static TraceContextState? Current => AmbientState.Value;

    public static string CurrentTraceId
    {
        get
        {
            var ambient = AmbientState.Value;
            if (!string.IsNullOrWhiteSpace(ambient?.TraceId))
                return ambient.TraceId;

            var activity = Activity.Current;
            return activity != null && activity.TraceId != default
                ? activity.TraceId.ToString()
                : string.Empty;
        }
    }

    public static string CurrentSpanId
    {
        get
        {
            var ambient = AmbientState.Value;
            if (!string.IsNullOrWhiteSpace(ambient?.SpanId))
                return ambient.SpanId;

            var activity = Activity.Current;
            return activity != null && activity.SpanId != default
                ? activity.SpanId.ToString()
                : string.Empty;
        }
    }

    public static string CurrentParentSpanId
    {
        get
        {
            var ambient = AmbientState.Value;
            if (!string.IsNullOrWhiteSpace(ambient?.ParentSpanId))
                return ambient.ParentSpanId;

            var activity = Activity.Current;
            return activity != null && activity.ParentSpanId != default
                ? activity.ParentSpanId.ToString()
                : string.Empty;
        }
    }

    public static string CurrentCorrelationId
    {
        get
        {
            var ambient = AmbientState.Value;
            if (!string.IsNullOrWhiteSpace(ambient?.CorrelationId))
                return ambient.CorrelationId;

            return CurrentTraceId;
        }
    }

    public static string CurrentAccountId => AmbientState.Value?.AccountId ?? string.Empty;
    public static string CurrentClientIp => AmbientState.Value?.ClientIp ?? string.Empty;
    public static string CurrentProcessUid => AmbientState.Value?.ProcessUid ?? string.Empty;
    public static bool HasSystemError => AmbientState.Value?.HasSystemError ?? false;
    public static string LastSystemErrorCode => AmbientState.Value?.LastSystemErrorCode ?? string.Empty;
    public static string LastSystemErrorMessage => AmbientState.Value?.LastSystemErrorMessage ?? string.Empty;

    public static void MarkSystemError(string? errorCode, string? errorMessage) =>
        AmbientState.Value?.MarkSystemError(errorCode, errorMessage);

    public static void SetAccountId(string? accountId)
    {
        if (!string.IsNullOrWhiteSpace(accountId) && AmbientState.Value != null)
            AmbientState.Value.AccountId = accountId.Trim();
    }

    public static IDisposable BeginScope(
        string? traceparent = null,
        string? explicitTraceId = null,
        string? explicitCorrelationId = null,
        string? accountId = null,
        string? clientIp = null,
        string? processUid = null,
        string correlationPrefix = TrackerPipelineConstants.DefaultCorrelationPrefix)
    {
        string traceId = string.Empty;
        string parentSpanId = string.Empty;

        if (!string.IsNullOrWhiteSpace(traceparent) && TryParseTraceparent(traceparent, out var parsedTraceId, out var parsedParentSpanId))
        {
            traceId = parsedTraceId;
            parentSpanId = parsedParentSpanId;
        }

        if (string.IsNullOrWhiteSpace(traceId) && !string.IsNullOrWhiteSpace(explicitTraceId))
            traceId = NormalizeTraceId(explicitTraceId);

        if (string.IsNullOrWhiteSpace(traceId))
        {
            var activity = Activity.Current;
            if (activity != null && activity.TraceId != default)
                traceId = activity.TraceId.ToString();
        }

        if (string.IsNullOrWhiteSpace(traceId))
            traceId = GenerateTraceId();

        var currentActivity = Activity.Current;
        string activitySpanId = currentActivity != null && currentActivity.SpanId != default
            ? currentActivity.SpanId.ToString()
            : string.Empty;

        string spanId = !string.IsNullOrWhiteSpace(activitySpanId) &&
                        !string.Equals(activitySpanId, parentSpanId, StringComparison.OrdinalIgnoreCase) &&
                        currentActivity != null &&
                        string.Equals(currentActivity.TraceId.ToString(), traceId, StringComparison.OrdinalIgnoreCase)
            ? activitySpanId
            : GenerateSpanId();

        if (string.IsNullOrWhiteSpace(parentSpanId) && currentActivity != null && currentActivity.ParentSpanId != default)
            parentSpanId = currentActivity.ParentSpanId.ToString();

        Activity? startedActivity = null;
        if (traceId.Length == 32 && IsLowerOrHex(traceId))
        {
            bool activityMatches = currentActivity != null
                                   && currentActivity.TraceId != default
                                   && string.Equals(currentActivity.TraceId.ToString(), traceId, StringComparison.OrdinalIgnoreCase)
                                   && (string.IsNullOrWhiteSpace(parentSpanId) ||
                                       string.Equals(currentActivity.ParentSpanId.ToString(), parentSpanId, StringComparison.OrdinalIgnoreCase));
            if (!activityMatches)
            {
                try
                {
                    var activityTraceId = ActivityTraceId.CreateFromString(traceId.AsSpan());
                    var activityParentSpanId = !string.IsNullOrWhiteSpace(parentSpanId) && parentSpanId.Length == 16 && IsLowerOrHex(parentSpanId)
                        ? ActivitySpanId.CreateFromString(parentSpanId.AsSpan())
                        : default;

                    startedActivity = new Activity("NpOn.TraceScope");
                    startedActivity.SetIdFormat(ActivityIdFormat.W3C);
                    startedActivity.SetParentId(activityTraceId, activityParentSpanId, ActivityTraceFlags.Recorded);
                    startedActivity.Start();
                    spanId = startedActivity.SpanId.ToString();
                }
                catch
                {
                    startedActivity = null;
                }
            }
        }

        string correlationId = !string.IsNullOrWhiteSpace(explicitCorrelationId)
            ? explicitCorrelationId.Trim()
            : GenerateCorrelationId(correlationPrefix);

        var previous = AmbientState.Value;
        AmbientState.Value = new TraceContextState
        {
            TraceId = traceId,
            SpanId = spanId,
            ParentSpanId = parentSpanId,
            CorrelationId = correlationId,
            AccountId = accountId?.Trim() ?? previous?.AccountId ?? string.Empty,
            ClientIp = clientIp?.Trim() ?? previous?.ClientIp ?? string.Empty,
            ProcessUid = processUid?.Trim() ?? previous?.ProcessUid ?? string.Empty
        };

        IDisposable ambientGuard = AmbientTraceContext.Push(traceId, spanId, parentSpanId, correlationId);
        return new ScopeGuard(previous, ambientGuard, startedActivity, currentActivity);
    }

    public static bool TryParseTraceparent(string? traceparent, out string traceId, out string spanId)
    {
        traceId = string.Empty;
        spanId = string.Empty;

        if (string.IsNullOrWhiteSpace(traceparent))
            return false;

        string[] parts = traceparent.Trim().Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4)
            return false;

        string candidateTrace = parts[1];
        string candidateSpan = parts[2];
        if (candidateTrace.Length != 32 || !IsLowerOrHex(candidateTrace) || IsAllZero(candidateTrace))
            return false;
        if (candidateSpan.Length != 16 || !IsLowerOrHex(candidateSpan) || IsAllZero(candidateSpan))
            return false;

        traceId = candidateTrace.ToLowerInvariant();
        spanId = candidateSpan.ToLowerInvariant();
        return true;
    }

    public static string FormatTraceparent(string? traceId = null, string? spanId = null)
    {
        string t = NormalizeTraceId(string.IsNullOrWhiteSpace(traceId) ? CurrentTraceId : traceId);
        if (t.Length != 32 || !IsLowerOrHex(t))
            t = GenerateTraceId();

        string s = string.IsNullOrWhiteSpace(spanId) ? CurrentSpanId : spanId.Trim().ToLowerInvariant();
        if (s.Length != 16 || !IsLowerOrHex(s))
            s = GenerateSpanId();

        return $"00-{t}-{s}-01";
    }

    public static string GenerateTraceId() => ActivityTraceId.CreateRandom().ToString();
    public static string GenerateSpanId() => ActivitySpanId.CreateRandom().ToString();

    public static string GenerateCorrelationId(string prefix = TrackerPipelineConstants.DefaultCorrelationPrefix)
    {
        string safePrefix = string.IsNullOrWhiteSpace(prefix) ? TrackerPipelineConstants.DefaultCorrelationPrefix : prefix.Trim();
        DateTimeOffset nowVn = DateTimeOffset.UtcNow.ToOffset(VietnamUtcOffset);
        Span<char> suffix = stackalloc char[CorrelationRandomLength];
        Span<byte> randomBytes = stackalloc byte[CorrelationRandomLength];
        RandomNumberGenerator.Fill(randomBytes);
        for (int i = 0; i < CorrelationRandomLength; i++)
        {
            suffix[i] = CorrelationAlphabet[randomBytes[i] & 31];
        }

        return $"{safePrefix}-{nowVn:yyyyMMdd}-{nowVn:HHmmss}-{suffix.ToString()}";
    }

    private static string NormalizeTraceId(string raw)
    {
        string trimmed = raw.Trim();
        return Guid.TryParse(trimmed, out var guid) ? guid.ToString("N") : trimmed.ToLowerInvariant();
    }

    private static bool IsLowerOrHex(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private static bool IsAllZero(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '0')
                return false;
        }
        return true;
    }

    private sealed class ScopeGuard(
        TraceContextState? previous,
        IDisposable ambientGuard,
        Activity? startedActivity,
        Activity? previousActivity) : IDisposable
    {
        public void Dispose()
        {
            if (startedActivity != null)
            {
                startedActivity.Stop();
                Activity.Current = previousActivity;
            }
            ambientGuard.Dispose();
            AmbientState.Value = previous;
        }
    }
}
