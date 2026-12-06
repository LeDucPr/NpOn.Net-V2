using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Iceberg;

public enum EClickHouseS3Format : byte
{
    [Display(Name = "Parquet")] Parquet = 1,
    [Display(Name = "ORC")] Orc = 2,
    [Display(Name = "Avro")] Avro = 3,
    [Display(Name = "Arrow")] Arrow = 4,
    [Display(Name = "JSONEachRow")] JsonEachRow = 5,
    [Display(Name = "CSVWithNames")] CsvWithNames = 6,
    [Display(Name = "RawBLOB")] RawBlob = 7,
}

public sealed record ClickHouseParameterizedQuery(
    string Sql,
    IReadOnlyDictionary<string, string> Parameters);

/// <summary>
/// Builds injection-safe ClickHouse s3(...) and icebergS3(...) table-function URIs and queries
/// for querying Parquet medical waveforms, DICOM metadata catalogs, and Apache Iceberg tables stored on MinIO.
/// </summary>
public static partial class IcebergClickHouseUriBuilder
{
    private static readonly Regex SafeEndpointRegex = EndpointRegex();
    private static readonly Regex SafeBucketRegex = BucketRegex();
    private static readonly Regex SafeObjectPathRegex = ObjectPathRegex();
    private static readonly Regex SafeColumnProjectionRegex = ColumnProjectionRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9.\-:]{1,253}$", RegexOptions.Compiled)]
    private static partial Regex EndpointRegex();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]{1,61}[a-z0-9]$", RegexOptions.Compiled)]
    private static partial Regex BucketRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9/_\-.*=]+$", RegexOptions.Compiled)]
    private static partial Regex ObjectPathRegex();

    [GeneratedRegex(@"^(\*|[a-zA-Z_][a-zA-Z0-9_]*(\s*,\s*[a-zA-Z_][a-zA-Z0-9_]*)*)$", RegexOptions.Compiled)]
    private static partial Regex ColumnProjectionRegex();

    public static string BuildS3Uri(string endpoint, string bucket, string objectPath, bool useSsl = true)
    {
        ValidateEndpoint(endpoint);
        ValidateBucket(bucket);
        ValidateObjectPath(objectPath);

        var scheme = useSsl ? "https" : "http";
        var normalizedPath = objectPath.TrimStart('/');
        return $"{scheme}://{endpoint.Trim()}/{bucket}/{normalizedPath}";
    }

    public static ClickHouseParameterizedQuery BuildS3TableFunctionQuery(
        string endpoint,
        string bucket,
        string objectPath,
        EClickHouseS3Format format = EClickHouseS3Format.Parquet,
        string columns = "*",
        bool useSsl = true,
        bool includeNamedCredentials = true)
    {
        var uri = BuildS3Uri(endpoint, bucket, objectPath, useSsl);
        ValidateColumns(columns);

        var formatName = format switch
        {
            EClickHouseS3Format.Parquet => "Parquet",
            EClickHouseS3Format.Orc => "ORC",
            EClickHouseS3Format.Avro => "Avro",
            EClickHouseS3Format.Arrow => "Arrow",
            EClickHouseS3Format.JsonEachRow => "JSONEachRow",
            EClickHouseS3Format.CsvWithNames => "CSVWithNames",
            EClickHouseS3Format.RawBlob => "RawBLOB",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported ClickHouse S3 format.")
        };

        var sql = includeNamedCredentials
            ? $"SELECT {columns.Trim()} FROM s3({{s3_uri:String}}, {{s3_access_key:String}}, {{s3_secret_key:String}}, {{s3_format:String}})"
            : $"SELECT {columns.Trim()} FROM s3({{s3_uri:String}}, {{s3_format:String}})";

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["s3_uri"] = uri,
            ["s3_format"] = formatName
        };

        return new ClickHouseParameterizedQuery(sql, parameters);
    }

    public static ClickHouseParameterizedQuery BuildIcebergS3TableFunctionQuery(
        string endpoint,
        string bucket,
        string icebergTablePath,
        string columns = "*",
        bool useSsl = true,
        bool includeNamedCredentials = true)
    {
        var uri = BuildS3Uri(endpoint, bucket, icebergTablePath.TrimEnd('/') + "/", useSsl);
        ValidateColumns(columns);

        var sql = includeNamedCredentials
            ? $"SELECT {columns.Trim()} FROM icebergS3({{iceberg_uri:String}}, {{s3_access_key:String}}, {{s3_secret_key:String}})"
            : $"SELECT {columns.Trim()} FROM icebergS3({{iceberg_uri:String}})";

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["iceberg_uri"] = uri
        };

        return new ClickHouseParameterizedQuery(sql, parameters);
    }

    public static void ValidateEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || !SafeEndpointRegex.IsMatch(endpoint.Trim()))
            throw new ArgumentException($"Invalid MinIO/S3 endpoint: '{endpoint}'.", nameof(endpoint));
    }

    public static void ValidateBucket(string bucket)
    {
        if (string.IsNullOrWhiteSpace(bucket) || !SafeBucketRegex.IsMatch(bucket))
            throw new ArgumentException($"Invalid S3 bucket name: '{bucket}'.", nameof(bucket));
    }

    public static void ValidateObjectPath(string objectPath)
    {
        if (string.IsNullOrWhiteSpace(objectPath))
            throw new ArgumentException("Object path cannot be null or empty.", nameof(objectPath));

        if (objectPath.Contains("..", StringComparison.Ordinal)
            || objectPath.Contains('\'', StringComparison.Ordinal)
            || objectPath.Contains('"', StringComparison.Ordinal)
            || objectPath.Contains(';', StringComparison.Ordinal)
            || objectPath.Contains('\r', StringComparison.Ordinal)
            || objectPath.Contains('\n', StringComparison.Ordinal)
            || !SafeObjectPathRegex.IsMatch(objectPath))
        {
            throw new ArgumentException($"Unsafe or invalid S3 object path detected: '{objectPath}'.", nameof(objectPath));
        }
    }

    private static void ValidateColumns(string columns)
    {
        if (string.IsNullOrWhiteSpace(columns) || !SafeColumnProjectionRegex.IsMatch(columns.Trim()))
            throw new ArgumentException($"Unsafe or invalid column projection: '{columns}'.", nameof(columns));
    }
}
