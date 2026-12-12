using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.MinIoFactory.FactoryResults;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.MinIoFactory;

/// <summary>
/// UDAL factory wrapper for MinIO S3-compatible object storage.
/// </summary>
public class MinIoFactoryWrapper : BaseDbFactoryWrapper, IMinIoFactoryWrapper
{
    /// <summary>
    /// Initializes a new instance of <see cref="MinIoFactoryWrapper"/> from a connection string or endpoint.
    /// Supports <c>Endpoint=...;AccessKey=...;SecretKey=...;Region=...;UseSsl=...;Bucket=...</c> format.
    /// </summary>
    public MinIoFactoryWrapper(
        string openConnectString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(openConnectString);
        DbType = EDb.MinIo;
        MinIoConnectOptions option = ParseConnectionString(openConnectString);
        Factory = new MinIoDriverFactory(option, connectionNumber);
        if (isUseCaching)
        {
            this.AddToDbFactoryWrapperCache();
        }
    }

    /// <summary>
    /// Initializes a new instance of <see cref="MinIoFactoryWrapper"/> from an <see cref="INpOnConnectOption"/>.
    /// </summary>
    public MinIoFactoryWrapper(
        INpOnConnectOption connectOption,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(connectOption);
        if (connectOption is not MinIoConnectOptions)
        {
            throw new ArgumentException("connectOption must be a MinIoConnectOptions.", nameof(connectOption));
        }

        DbType = EDb.MinIo;
        Factory = new MinIoDriverFactory(connectOption, connectionNumber);
        if (isUseCaching)
        {
            this.AddToDbFactoryWrapperCache();
        }
    }

    private static MinIoConnectOptions ParseConnectionString(string connectionString)
    {
        var option = new MinIoConnectOptions();
        if (!connectionString.Contains('=', StringComparison.Ordinal))
        {
            return (MinIoConnectOptions)option.SetEndpoint(connectionString).SetConnectionString(connectionString);
        }

        string? endpoint = null;
        string? accessKey = null;
        string? secretKey = null;
        string? region = null;
        string? defaultBucket = null;
        bool? useSsl = null;

        string[] segments = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string segment in segments)
        {
            int eqIdx = segment.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            string key = segment[..eqIdx].Trim();
            string val = segment[(eqIdx + 1)..].Trim();

            if (key.Equals("Endpoint", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                endpoint = val;
            }
            else if (key.Equals("AccessKey", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("Username", StringComparison.OrdinalIgnoreCase))
            {
                accessKey = val;
            }
            else if (key.Equals("SecretKey", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("Password", StringComparison.OrdinalIgnoreCase))
            {
                secretKey = val;
            }
            else if (key.Equals("Region", StringComparison.OrdinalIgnoreCase))
            {
                region = val;
            }
            else if (key.Equals("Bucket", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("DefaultBucket", StringComparison.OrdinalIgnoreCase))
            {
                defaultBucket = val;
            }
            else if (key.Equals("UseSsl", StringComparison.OrdinalIgnoreCase) &&
                     bool.TryParse(val, out bool parsedSsl))
            {
                useSsl = parsedSsl;
            }
        }

        option.SetConnectionString(connectionString);
        if (!string.IsNullOrWhiteSpace(endpoint)) option.SetEndpoint(endpoint);
        if (!string.IsNullOrWhiteSpace(accessKey) || !string.IsNullOrWhiteSpace(secretKey))
            option.SetCredentials(accessKey ?? string.Empty, secretKey ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(region)) option.SetRegion(region);
        if (!string.IsNullOrWhiteSpace(defaultBucket)) option.SetDefaultBucket(defaultBucket);
        if (useSsl.HasValue) option.SetUseSsl(useSsl.Value);

        return option;
    }
}
