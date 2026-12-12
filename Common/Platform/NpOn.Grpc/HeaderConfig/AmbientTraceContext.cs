using System.Diagnostics;

namespace Common.Extensions.NpOn.HeaderConfig;

/// <summary>
/// Immutable ambient correlation snapshot shared across Common libraries (e.g., Serilog enrichment in Hosting.AspNetCore
/// and TraceContext in Observability.Tracker) without introducing circular project dependencies.
/// </summary>
public readonly record struct AmbientTraceSnapshot(
    string TraceId,
    string SpanId,
    string ParentSpanId,
    string CorrelationId);

/// <summary>
/// Zero-dependency AsyncLocal bridge allowing logging enrichers and interceptors in lower layers
/// to read the active W3C TraceId, SpanId, ParentSpanId, and CorrelationId.
/// </summary>
public static class AmbientTraceContext
{
    private static readonly AsyncLocal<AmbientTraceSnapshot?> State = new();

    public static AmbientTraceSnapshot? Current => State.Value;

    public static string CurrentTraceId
    {
        get
        {
            var current = State.Value;
            if (current.HasValue && !string.IsNullOrWhiteSpace(current.Value.TraceId))
                return current.Value.TraceId;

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
            var current = State.Value;
            if (current.HasValue && !string.IsNullOrWhiteSpace(current.Value.SpanId))
                return current.Value.SpanId;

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
            var current = State.Value;
            if (current.HasValue && !string.IsNullOrWhiteSpace(current.Value.ParentSpanId))
                return current.Value.ParentSpanId;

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
            var current = State.Value;
            if (current.HasValue && !string.IsNullOrWhiteSpace(current.Value.CorrelationId))
                return current.Value.CorrelationId;

            return CurrentTraceId;
        }
    }

    public static IDisposable Push(
        string traceId,
        string spanId,
        string parentSpanId,
        string correlationId)
    {
        var previous = State.Value;
        State.Value = new AmbientTraceSnapshot(
            traceId ?? string.Empty,
            spanId ?? string.Empty,
            parentSpanId ?? string.Empty,
            correlationId ?? string.Empty);
        return new ScopeGuard(previous);
    }

    private sealed class ScopeGuard(AmbientTraceSnapshot? previous) : IDisposable
    {
        public void Dispose() => State.Value = previous;
    }
}
