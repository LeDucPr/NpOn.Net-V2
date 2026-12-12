namespace NpOn.CommonGrpcCall;

/// <summary>
/// Configuration options for resilient and fault-tolerant gRPC client connections.
/// Allows microservices to start and execute gracefully even when downstream services are offline or not registered.
/// </summary>
public class ResilientGrpcClientOptions
{
    public bool IsOptional { get; set; } = true;
    public bool AllowGracefulDegradation { get; set; } = true;
    public bool EnableSagaOutboxFallback { get; set; } = false;
    public int MaxRetries { get; set; } = 3;
    public Func<string, string, object?, object?>? FallbackFactory { get; set; }
    public Action<string, string, object?>? OnSagaOutboxRecorded { get; set; }
}
