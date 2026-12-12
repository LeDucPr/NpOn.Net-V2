using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Configuration options governing gateway and gRPC telemetry capture and publishing.
/// </summary>
public sealed class TrackerPipelineOptions
{
    public bool Enabled { get; set; } = true;
    public bool CapturePayload { get; set; } = true;
    public string ServiceName { get; set; } = TrackerPipelineConstants.DefaultServiceName;
    public string CorrelationPrefix { get; set; } = TrackerPipelineConstants.DefaultCorrelationPrefix;
    public double SlowRequestWarningThresholdMs { get; set; } = TrackerPipelineConstants.DefaultSlowRequestWarningThresholdMs;
    public double SlowGrpcWarningThresholdMs { get; set; } = TrackerPipelineConstants.DefaultSlowGrpcWarningThresholdMs;
    public bool EnableWalFallback { get; set; } = true;
    public string WalDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "npon-telemetry-wal");
    public int MaxWalFiles { get; set; } = 200;
    public int CircuitBreakerFailureThreshold { get; set; } = TrackerPipelineConstants.CircuitBreakerFailureThreshold;
    public int CircuitBreakerOpenSeconds { get; set; } = TrackerPipelineConstants.CircuitBreakerOpenSeconds;

    public static TrackerPipelineOptions FromConfiguration()
    {
        var enabledRaw = EApplicationConfiguration.IsUseTrackerLogPipeline.GetAppSettingConfig();
        var captureRaw = EApplicationConfiguration.TrackerLogCapturePayload.GetAppSettingConfig();
        var serviceName = Environment.GetEnvironmentVariable("TrackerServiceName");
        if (string.IsNullOrWhiteSpace(serviceName))
            serviceName = EApplicationConfiguration.AppName.GetAppSettingConfig().AsDefaultString();

        var walDir = Environment.GetEnvironmentVariable("TrackerWalDirectory");
        var prefix = Environment.GetEnvironmentVariable("TrackerCorrelationPrefix");

        return new TrackerPipelineOptions
        {
            Enabled = string.IsNullOrWhiteSpace(enabledRaw) || enabledRaw.AsDefaultBool(true),
            CapturePayload = string.IsNullOrWhiteSpace(captureRaw) || captureRaw.AsDefaultBool(true),
            ServiceName = string.IsNullOrWhiteSpace(serviceName)
                ? TrackerPipelineConstants.DefaultServiceName
                : serviceName.Trim(),
            CorrelationPrefix = string.IsNullOrWhiteSpace(prefix)
                ? TrackerPipelineConstants.DefaultCorrelationPrefix
                : prefix.Trim(),
            WalDirectory = string.IsNullOrWhiteSpace(walDir)
                ? Path.Combine(Path.GetTempPath(), "npon-telemetry-wal")
                : walDir.Trim()
        };
    }
}

/// <summary>
/// Immutable in-memory telemetry record produced on hot paths and shipped in background batches via <see cref="ITrackerLogBatchShipper"/>.
/// </summary>
public sealed record TrackerTelemetryRecord
{
    public long EventDateUnixMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public ETrackerPipelineLogLevel Level { get; init; } = ETrackerPipelineLogLevel.Information;
    public string Source { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public ETrackerPipelineLogType[] TrackerLogTypes { get; init; } = [ETrackerPipelineLogType.TraceLog];
    public Dictionary<string, string>? Attributes { get; init; }

    public string TraceId { get; init; } = string.Empty;
    public string CorrelationId { get; init; } = string.Empty;
    public string ServiceName { get; init; } = string.Empty;
    public string ActionName { get; init; } = string.Empty;
    public ETrackerPipelineCategory Category { get; init; } = ETrackerPipelineCategory.GatewayHttpRequest;
    public ETrackerPipelineSeverity SeverityBucket { get; init; } = ETrackerPipelineSeverity.Normal;
    public bool IsSuccess { get; init; } = true;
    public bool HasWarning { get; init; }
    public int StatusCode { get; init; }
    public double DurationMs { get; init; }
    public string QueryCode { get; init; } = string.Empty;
    public string ErrorCode { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public string InputPayload { get; init; } = string.Empty;
    public string OutputSummary { get; init; } = string.Empty;
    public string ClientIp { get; init; } = string.Empty;
    public string AccountId { get; init; } = string.Empty;
    public string ProcessUid { get; init; } = string.Empty;
    public string SpanId { get; init; } = string.Empty;
    public string ParentSpanId { get; init; } = string.Empty;
    public string TargetService { get; init; } = string.Empty;
    public string TargetEndpoint { get; init; } = string.Empty;
}
