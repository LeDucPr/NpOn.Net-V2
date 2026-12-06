using Common.Extensions.NpOn.CommonDb.Connections;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Connections;

public class MinIoConnectOptions : NpOnDbConnectOption<MinIoDriver>
{
    public string Endpoint { get; private set; } = string.Empty;
    public string AccessKey { get; private set; } = string.Empty;
    public string SecretKey { get; private set; } = string.Empty;
    public string Region { get; private set; } = "us-east-1";
    public bool UseSsl { get; private set; } = true;
    public string? DefaultBucket { get; private set; }
    public MinIoObjectLockConfig? ObjectLock { get; private set; }

    public MinIoConnectOptions SetEndpoint(string endpoint)
    {
        Endpoint = endpoint?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(Endpoint) && string.IsNullOrWhiteSpace(ConnectionString))
            SetConnectionString(Endpoint);
        return this;
    }

    public MinIoConnectOptions SetCredentials(string accessKey, string secretKey)
    {
        AccessKey = accessKey?.Trim() ?? string.Empty;
        SecretKey = secretKey ?? string.Empty;
        return this;
    }

    public MinIoConnectOptions SetRegion(string region)
    {
        Region = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region.Trim();
        return this;
    }

    public MinIoConnectOptions SetUseSsl(bool useSsl)
    {
        UseSsl = useSsl;
        return this;
    }

    public MinIoConnectOptions SetDefaultBucket(string bucketName)
    {
        DefaultBucket = bucketName?.Trim();
        return this;
    }

    public MinIoConnectOptions SetObjectLock(MinIoObjectLockConfig config)
    {
        ObjectLock = config;
        return this;
    }

    public override bool IsConnectValid()
    {
        var effectiveEndpoint = !string.IsNullOrWhiteSpace(Endpoint) ? Endpoint : ConnectionString;
        if (string.IsNullOrWhiteSpace(effectiveEndpoint)
            || string.IsNullOrWhiteSpace(AccessKey)
            || string.IsNullOrWhiteSpace(SecretKey))
        {
            Logger.LogError("Endpoint, AccessKey, and SecretKey are required for {TypeName}", GetType().Name);
            return false;
        }

        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        var effectiveEndpoint = !string.IsNullOrWhiteSpace(Endpoint) ? Endpoint : ConnectionString;
        return base.IsValid(propertyName)
               && !string.IsNullOrWhiteSpace(effectiveEndpoint)
               && !string.IsNullOrWhiteSpace(AccessKey)
               && !string.IsNullOrWhiteSpace(SecretKey);
    }
}
