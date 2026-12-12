using System.Collections.Concurrent;
using System.Text;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Results;

public static class MinIoUtils
{
    private static readonly ConcurrentDictionary<string, string> ExtensionMimeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".dcm"] = "application/dicom",
        [".dicom"] = "application/dicom",
        [".parquet"] = "application/vnd.apache.parquet",
        [".avro"] = "application/avro",
        [".json"] = "application/json",
        [".ndjson"] = "application/x-ndjson",
        [".hl7"] = "x-application/hl7-v2+er7",
        [".edf"] = "application/octet-stream",
        [".wfdb"] = "application/octet-stream",
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".csv"] = "text/csv",
        [".txt"] = "text/plain",
        [".xml"] = "application/xml",
        [".gz"] = "application/gzip",
        [".zst"] = "application/zstd",
    };

    public static string DetectContentType(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
            return "application/octet-stream";

        var ext = Path.GetExtension(objectKey);
        if (!string.IsNullOrEmpty(ext) && ExtensionMimeMap.TryGetValue(ext, out var mime))
            return mime;

        return "application/octet-stream";
    }

    /// <summary>
    /// Sanitizes an S3 object key to prevent path traversal, leading slashes, and control characters.
    /// </summary>
    public static string SanitizeObjectKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("S3 object key cannot be null or whitespace.", nameof(key));

        var normalized = key.Replace('\\', '/').Trim().TrimStart('/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);

        var safeSegments = new List<string>(segments.Length);
        foreach (var seg in segments)
        {
            if (seg == "." || seg == "..")
                throw new ArgumentException($"S3 object key contains forbidden path traversal segment '{seg}'.", nameof(key));

            foreach (var ch in seg)
            {
                if (char.IsControl(ch))
                    throw new ArgumentException("S3 object key contains control characters.", nameof(key));
            }

            safeSegments.Add(seg);
        }

        if (safeSegments.Count == 0)
            throw new ArgumentException("S3 object key resolves to empty path.", nameof(key));

        return string.Join('/', safeSegments);
    }

    /// <summary>
    /// Builds a ClickHouse s3(...) table function expression for querying Parquet files stored in MinIO/S3.
    /// </summary>
    public static string BuildClickHouseS3ParquetUri(
        string endpoint,
        string bucket,
        string objectPath,
        bool useSsl = true,
        string format = "Parquet")
    {
        var scheme = useSsl ? "https" : "http";
        var cleanEndpoint = endpoint.Trim().TrimEnd('/');
        if (cleanEndpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            cleanEndpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = string.Empty;
        }

        var safeBucket = bucket.Trim().Trim('/');
        var safePath = SanitizeObjectKey(objectPath);
        var baseUrl = string.IsNullOrEmpty(scheme) ? cleanEndpoint : $"{scheme}://{cleanEndpoint}";
        return $"s3('{baseUrl}/{safeBucket}/{safePath}', '{format}')";
    }

    /// <summary>
    /// Builds a canonical Apache Iceberg table S3 location URI: s3a://{bucket}/{warehouse}/{namespace}/{table}
    /// </summary>
    public static string BuildIcebergTableUri(
        string bucket,
        string warehousePrefix,
        string @namespace,
        string tableName)
    {
        var safeBucket = bucket.Trim().Trim('/');
        var safeWarehouse = SanitizeObjectKey(warehousePrefix);
        var safeNs = SanitizeObjectKey(@namespace);
        var safeTable = SanitizeObjectKey(tableName);
        return $"s3a://{safeBucket}/{safeWarehouse}/{safeNs}/{safeTable}";
    }

    /// <summary>
    /// Builds standardized DICOM/waveform object metadata headers for medical compliance & indexing.
    /// </summary>
    public static Dictionary<string, string> BuildMedicalObjectMetadata(
        string patientPseudoId,
        string modality,
        string studyInstanceUid,
        string? retentionPolicy = null)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["x-amz-meta-patient-pseudo-id"] = patientPseudoId,
            ["x-amz-meta-modality"] = modality,
            ["x-amz-meta-study-uid"] = studyInstanceUid,
            ["x-amz-meta-ingested-utc"] = DateTime.UtcNow.ToString("O"),
        };

        if (!string.IsNullOrWhiteSpace(retentionPolicy))
            headers["x-amz-meta-hipaa-retention"] = retentionPolicy;

        return headers;
    }

    public static string BytesToUtf8String(byte[]? data)
    {
        return data is { Length: > 0 } ? Encoding.UTF8.GetString(data) : string.Empty;
    }
}
