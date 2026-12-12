using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;

namespace Common.Applications.ApplicationsExtensions.NpOn.MinIoAppExtUse;

/// <summary>
/// Configuration options for registering MinIO object storage UDAL services.
/// </summary>
public sealed record MinIoProviderOptions
{
    /// <summary>
    /// Gets or sets whether MinIO registration is enabled. Defaults to <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a MinIO connection string (<c>Endpoint=...;AccessKey=...;SecretKey=...</c>).
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets the MinIO server endpoint (used when <see cref="ConnectionString"/> is omitted).
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the MinIO access key.
    /// </summary>
    public string? AccessKey { get; set; }

    /// <summary>
    /// Gets or sets the MinIO secret key.
    /// </summary>
    public string? SecretKey { get; set; }

    /// <summary>
    /// Gets or sets the S3 region. Defaults to <c>us-east-1</c>.
    /// </summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>
    /// Gets or sets whether TLS/SSL is enabled. Defaults to <c>true</c>.
    /// </summary>
    public bool UseSsl { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional default bucket name.
    /// </summary>
    public string? DefaultBucket { get; set; }

    /// <summary>
    /// Gets or sets optional HIPAA WORM object-lock defaults.
    /// </summary>
    public MinIoObjectLockConfig? ObjectLock { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of pooled connections. Defaults to 16 when omitted or non-positive.
    /// </summary>
    public int? ConnectionNumber { get; set; }

    /// <summary>
    /// Gets or sets an optional <see cref="IObjectPoolStore"/> reference (retained for provider registration parity).
    /// </summary>
    public IObjectPoolStore? PoolStore { get; set; }

    /// <summary>
    /// Gets or sets whether the factory wrapper is added to the internal wrapper cache. Defaults to <c>true</c>.
    /// </summary>
    public bool IsUseCaching { get; set; } = true;
}
