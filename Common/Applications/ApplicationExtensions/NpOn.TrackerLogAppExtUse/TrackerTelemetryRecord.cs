using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using NpOn.Protos.Tracker.V1;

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

    /// <summary>
    /// Builds options from EApplicationConfiguration and standard environment variables, keeping safe defaults otherwise.
    /// </summary>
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
/// Immutable in-memory telemetry record produced on hot paths and serialized to TrackerLogAddCommand in background batches.
/// </summary>
public sealed class TrackerTelemetryRecord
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

    /// <summary>
    /// Converts this record to the protobuf TrackerLogAddCommand ensuring non-null proto3 string fields.
    /// </summary>
    public TrackerLogAddCommand ToProtoCommand()
    {
        var command = new TrackerLogAddCommand
        {
            EventDateUnixMs = EventDateUnixMs,
            Level = (int)Level,
            Source = Source ?? string.Empty,
            Message = SensitiveDataMasker.Truncate(Message, TrackerPipelineConstants.MaxMessageLength),
            TraceId = TraceId ?? string.Empty,
            CorrelationId = CorrelationId ?? string.Empty,
            ServiceName = ServiceName ?? string.Empty,
            ActionName = ActionName ?? string.Empty,
            Category = (int)Category,
            SeverityBucket = (int)SeverityBucket,
            IsSuccess = IsSuccess,
            HasWarning = HasWarning,
            StatusCode = StatusCode,
            DurationMs = DurationMs,
            QueryCode = QueryCode ?? string.Empty,
            ErrorCode = ErrorCode ?? string.Empty,
            ErrorMessage = SensitiveDataMasker.Truncate(ErrorMessage, TrackerPipelineConstants.MaxErrorMessageLength),
            InputPayload = SensitiveDataMasker.Truncate(InputPayload, TrackerPipelineConstants.MaxInputPayloadLength),
            OutputSummary = SensitiveDataMasker.Truncate(OutputSummary, TrackerPipelineConstants.MaxOutputSummaryLength),
            ClientIp = ClientIp ?? string.Empty,
            AccountId = AccountId ?? string.Empty,
            ProcessUid = ProcessUid ?? string.Empty
        };

        if (TrackerLogTypes is { Length: > 0 })
        {
            foreach (var logType in TrackerLogTypes)
            {
                command.TrackerLogTypes.Add((int)logType);
            }
        }

        if (Attributes is { Count: > 0 })
        {
            foreach (var kvp in Attributes)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                {
                    continue;
                }

                command.Attributes[kvp.Key] = SensitiveDataMasker.IsSensitiveKey(kvp.Key)
                    ? TrackerPipelineConstants.MaskedValue
                    : SensitiveDataMasker.Truncate(kvp.Value, TrackerPipelineConstants.MaxAttributeValueLength);
            }
        }

        return command;
    }
}
