using System.Text.RegularExpressions;
using Common.Extensions.NpOn.CommonDb.Connections;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.DuckDbExtCm.Connections;

public partial class DuckDbConnectOptions : NpOnDbConnectOption<DuckDbDriver>
{
    [GeneratedRegex(@"^[a-zA-Z0-9\.\-:_]+$", RegexOptions.Compiled)]
    private static partial Regex SafeTokenRegex();

    [GeneratedRegex(@"^[0-9]+(KB|MB|GB|TB)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MemoryLimitRegex();

    public string? S3Endpoint { get; private set; }
    public string? S3AccessKey { get; private set; }
    public string? S3SecretKey { get; private set; }
    public string S3Region { get; private set; } = "us-east-1";
    public bool S3UseSsl { get; private set; } = true;
    public string S3UrlStyle { get; private set; } = "path";
    public bool EnableHttpfs { get; private set; }
    public bool EnableIceberg { get; private set; }
    public bool AutoConfigureExtensions { get; private set; }
    public int? Threads { get; private set; }
    public string? MemoryLimit { get; private set; }

    public DuckDbConnectOptions SetS3Config(
        string endpoint,
        string accessKey,
        string secretKey,
        string region = "us-east-1",
        bool useSsl = true,
        string urlStyle = "path")
    {
        S3Endpoint = endpoint?.Trim();
        S3AccessKey = accessKey?.Trim();
        S3SecretKey = secretKey;
        S3Region = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region.Trim();
        S3UseSsl = useSsl;
        S3UrlStyle = string.Equals(urlStyle, "vhost", StringComparison.OrdinalIgnoreCase) ? "vhost" : "path";
        EnableHttpfs = true;
        return this;
    }

    public DuckDbConnectOptions SetIcebergEnabled(bool enabled = true)
    {
        EnableIceberg = enabled;
        if (enabled) EnableHttpfs = true;
        return this;
    }

    public DuckDbConnectOptions SetAutoConfigureExtensions(bool autoConfigure)
    {
        AutoConfigureExtensions = autoConfigure;
        return this;
    }

    public DuckDbConnectOptions SetThreads(int threads)
    {
        if (threads <= 0)
            throw new ArgumentOutOfRangeException(nameof(threads), "Threads must be positive.");
        Threads = threads;
        return this;
    }

    public DuckDbConnectOptions SetMemoryLimit(string memoryLimit)
    {
        if (string.IsNullOrWhiteSpace(memoryLimit) || !MemoryLimitRegex().IsMatch(memoryLimit.Trim()))
            throw new ArgumentException($"Invalid DuckDB memory limit '{memoryLimit}'. Expected format like '2GB' or '512MB'.", nameof(memoryLimit));
        MemoryLimit = memoryLimit.Trim().ToUpperInvariant();
        return this;
    }

    public IReadOnlyList<string> BuildExtensionSetupStatements()
    {
        var statements = new List<string>();

        if (Threads.HasValue)
            statements.Add($"SET threads={Threads.Value};");

        if (!string.IsNullOrWhiteSpace(MemoryLimit))
            statements.Add($"SET memory_limit='{MemoryLimit}';");

        if (EnableHttpfs)
        {
            statements.Add("INSTALL httpfs;");
            statements.Add("LOAD httpfs;");
        }

        if (EnableIceberg)
        {
            statements.Add("INSTALL iceberg;");
            statements.Add("LOAD iceberg;");
        }

        if (!string.IsNullOrWhiteSpace(S3Endpoint))
        {
            var cleanEndpoint = S3Endpoint
                .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
                .TrimEnd('/');
            if (!SafeTokenRegex().IsMatch(cleanEndpoint))
                throw new ArgumentException($"Unsafe S3 endpoint '{S3Endpoint}'.");
            if (!SafeTokenRegex().IsMatch(S3Region))
                throw new ArgumentException($"Unsafe S3 region '{S3Region}'.");

            statements.Add($"SET s3_endpoint='{cleanEndpoint}';");
            statements.Add($"SET s3_region='{S3Region}';");
            statements.Add($"SET s3_use_ssl={(S3UseSsl ? "true" : "false")};");
            statements.Add($"SET s3_url_style='{S3UrlStyle}';");
            if (!string.IsNullOrWhiteSpace(S3AccessKey))
                statements.Add($"SET s3_access_key_id='{EscapeSqlLiteral(S3AccessKey)}';");
            if (!string.IsNullOrWhiteSpace(S3SecretKey))
                statements.Add($"SET s3_secret_access_key='{EscapeSqlLiteral(S3SecretKey)}';");
        }

        return statements;
    }

    private static string EscapeSqlLiteral(string value) => value.Replace("'", "''");

    public override bool IsConnectValid()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Logger.LogError("ConnectionString is required for {TypeName}", GetType().Name);
            return false;
        }
        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        return base.IsValid(propertyName) && !string.IsNullOrWhiteSpace(ConnectionString);
    }
}
