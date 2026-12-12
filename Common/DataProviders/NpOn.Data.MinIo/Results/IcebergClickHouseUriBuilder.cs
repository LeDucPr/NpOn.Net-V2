using System.Text.RegularExpressions;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Results;

/// <summary>
/// Builds strictly validated S3 / Apache Iceberg URIs and parameterized ClickHouse table-function queries
/// (s3(...) and icebergS3(...)) for DICOM, medical waveforms, and Parquet analytics without SQL/URI injection.
/// </summary>
public static partial class IcebergClickHouseUriBuilder
{
    private static readonly HashSet<string> AllowedFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "Parquet",
        "Arrow",
        "ORC",
        "JSONEachRow",
        "CSVWithNames",
        "RawBLOB"
    };

    [GeneratedRegex(@"^[a-z0-9][a-z0-9\-\.]{1,61}[a-z0-9]$", RegexOptions.Compiled)]
    private static partial Regex BucketNameRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9\.\-:_]+$", RegexOptions.Compiled)]
    private static partial Regex EndpointHostRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9/_\.\-\*\=\+]+$", RegexOptions.Compiled)]
    private static partial Regex ObjectPathRegex();

    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex ColumnIdentifierRegex();

    public static string ValidateAndBuildS3HttpUri(string endpoint, bool useSsl, string bucketName, string objectPath)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException("Endpoint cannot be null or empty.", nameof(endpoint));

        var normalizedEndpoint = endpoint.Trim()
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        if (!EndpointHostRegex().IsMatch(normalizedEndpoint))
            throw new ArgumentException($"Invalid MinIO/S3 endpoint '{endpoint}'.", nameof(endpoint));

        ValidateBucketName(bucketName);
        var normalizedPath = ValidateObjectPath(objectPath);

        var scheme = useSsl ? "https" : "http";
        return $"{scheme}://{normalizedEndpoint}/{bucketName}/{normalizedPath}";
    }

    public static (string Sql, Dictionary<string, string> Parameters) BuildParameterizedS3Query(
        string endpoint,
        bool useSsl,
        string bucketName,
        string objectPath,
        string format = "Parquet",
        IEnumerable<string>? selectColumns = null,
        int? limit = null)
    {
        if (!AllowedFormats.Contains(format))
            throw new ArgumentException($"Unsupported ClickHouse S3 format '{format}'.", nameof(format));

        var uri = ValidateAndBuildS3HttpUri(endpoint, useSsl, bucketName, objectPath);
        var projection = BuildProjection(selectColumns);
        var limitClause = BuildLimitClause(limit);

        var sql = $"SELECT {projection} FROM s3({{s3_uri:String}}, {{s3_access_key:String}}, {{s3_secret_key:String}}, {{s3_format:String}}){limitClause}";
        var parameters = new Dictionary<string, string>
        {
            ["s3_uri"] = uri,
            ["s3_format"] = format
        };
        return (sql, parameters);
    }

    public static (string Sql, Dictionary<string, string> Parameters) BuildParameterizedIcebergS3Query(
        string endpoint,
        bool useSsl,
        string bucketName,
        string warehouseTablePath,
        IEnumerable<string>? selectColumns = null,
        int? limit = null)
    {
        var uri = ValidateAndBuildS3HttpUri(endpoint, useSsl, bucketName, warehouseTablePath);
        var projection = BuildProjection(selectColumns);
        var limitClause = BuildLimitClause(limit);

        var sql = $"SELECT {projection} FROM icebergS3({{iceberg_uri:String}}, {{s3_access_key:String}}, {{s3_secret_key:String}}){limitClause}";
        var parameters = new Dictionary<string, string>
        {
            ["iceberg_uri"] = uri
        };
        return (sql, parameters);
    }

    public static void ValidateBucketName(string bucketName)
    {
        if (string.IsNullOrWhiteSpace(bucketName) || !BucketNameRegex().IsMatch(bucketName) || bucketName.Contains(".."))
            throw new ArgumentException($"Invalid S3 bucket name '{bucketName}'.", nameof(bucketName));
    }

    public static string ValidateObjectPath(string objectPath)
    {
        if (string.IsNullOrWhiteSpace(objectPath))
            throw new ArgumentException("Object path cannot be null or empty.", nameof(objectPath));

        var trimmed = objectPath.Trim().TrimStart('/');
        if (trimmed.Contains("..") || trimmed.Contains('\'') || trimmed.Contains(';') || trimmed.Contains('\\'))
            throw new ArgumentException($"Unsafe characters or path traversal detected in object path '{objectPath}'.", nameof(objectPath));

        if (!ObjectPathRegex().IsMatch(trimmed))
            throw new ArgumentException($"Invalid characters in S3 object path '{objectPath}'.", nameof(objectPath));

        return trimmed;
    }

    private static string BuildProjection(IEnumerable<string>? selectColumns)
    {
        if (selectColumns == null) return "*";
        var cols = selectColumns.ToList();
        if (cols.Count == 0) return "*";

        foreach (var col in cols)
        {
            if (string.IsNullOrWhiteSpace(col) || !ColumnIdentifierRegex().IsMatch(col))
                throw new ArgumentException($"Invalid ClickHouse column identifier '{col}'.", nameof(selectColumns));
        }

        return string.Join(", ", cols);
    }

    private static string BuildLimitClause(int? limit)
    {
        if (!limit.HasValue) return string.Empty;
        if (limit.Value <= 0 || limit.Value > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 1,000,000.");
        return $" LIMIT {limit.Value}";
    }
}
