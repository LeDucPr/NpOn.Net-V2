using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class NpOnSagaCoreOptions
{
    public int DefaultMaxOccRetries { get; set; } = 3;
    public int OutboxChannelCapacity { get; set; } = 50_000;
}

public interface ISagaRuntimeContext
{
    SagaOptimisticConcurrencyExecutor Executor { get; }
    SagaAuditChannel? AuditChannel { get; }
    ILoggerFactory? LoggerFactory { get; }
    IReadOnlyList<ISagaFieldPlugin> FieldPlugins { get; }
    NpOnSagaCoreOptions CoreOptions { get; }
    ISagaTelemetryObserver? TelemetryObserver { get; }
    ISagaPostgresMergeStrategy? PostgresMergeStrategy => null;
}

public sealed class SagaRuntimeContext : ISagaRuntimeContext
{
    public SagaOptimisticConcurrencyExecutor Executor { get; }
    public SagaAuditChannel? AuditChannel { get; }
    public ILoggerFactory? LoggerFactory { get; }
    public IReadOnlyList<ISagaFieldPlugin> FieldPlugins { get; }
    public NpOnSagaCoreOptions CoreOptions { get; }
    public ISagaTelemetryObserver? TelemetryObserver { get; }
    public ISagaPostgresMergeStrategy? PostgresMergeStrategy { get; }

    public SagaRuntimeContext(
        SagaOptimisticConcurrencyExecutor? executor = null,
        SagaAuditChannel? auditChannel = null,
        ILoggerFactory? loggerFactory = null,
        IEnumerable<ISagaFieldPlugin>? fieldPlugins = null,
        NpOnSagaCoreOptions? coreOptions = null,
        ISagaTelemetryObserver? telemetryObserver = null,
        ISagaPostgresMergeStrategy? postgresMergeStrategy = null)
    {
        CoreOptions = coreOptions ?? new NpOnSagaCoreOptions();
        LoggerFactory = loggerFactory;
        Executor = executor ?? new SagaOptimisticConcurrencyExecutor(
            loggerFactory?.CreateLogger<SagaOptimisticConcurrencyExecutor>());
        AuditChannel = auditChannel;
        FieldPlugins = fieldPlugins != null ? fieldPlugins.ToArray() : [];
        TelemetryObserver = telemetryObserver;
        PostgresMergeStrategy = postgresMergeStrategy;
    }
}

/// <summary>
/// Scoped/ambient accessor for Saga runtime dependencies with <see cref="AsyncLocal{T}"/> fallback,
/// replacing global mutable static registries to isolate concurrent DI hosts and parallel tests.
/// </summary>
public interface ISagaRuntimeAccessor
{
    ISagaRuntimeContext Current { get; }
    IDisposable BeginScope(ISagaRuntimeContext context);
}

public sealed class SagaRuntimeAccessor : ISagaRuntimeAccessor
{
    private static readonly AsyncLocal<ISagaRuntimeContext?> AmbientContext = new();
    private static readonly Lazy<ISagaRuntimeContext> DefaultFallbackContext =
        new(() => new SagaRuntimeContext(), LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly ISagaRuntimeContext? _diContext;

    public SagaRuntimeAccessor()
    {
    }

    public SagaRuntimeAccessor(ISagaRuntimeContext diContext)
    {
        _diContext = diContext;
    }

    public ISagaRuntimeContext Current =>
        AmbientContext.Value ?? _diContext ?? DefaultFallbackContext.Value;

    public static ISagaRuntimeContext ResolveCurrent(ISagaRuntimeAccessor? explicitAccessor = null) =>
        explicitAccessor?.Current ?? AmbientContext.Value ?? DefaultFallbackContext.Value;

    public IDisposable BeginScope(ISagaRuntimeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var previous = AmbientContext.Value;
        AmbientContext.Value = context;
        return new ScopeGuard(previous);
    }

    public static IDisposable BeginAmbientScope(ISagaRuntimeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var previous = AmbientContext.Value;
        AmbientContext.Value = context;
        return new ScopeGuard(previous);
    }

    private sealed class ScopeGuard(ISagaRuntimeContext? previous) : IDisposable
    {
        public void Dispose() => AmbientContext.Value = previous;
    }
}
