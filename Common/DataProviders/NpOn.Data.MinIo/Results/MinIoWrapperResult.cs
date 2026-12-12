using System.Data;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Results;

public sealed class MinIoObjectMetadata
{
    public string BucketName { get; init; } = string.Empty;
    public string ObjectKey { get; init; } = string.Empty;
    public long Size { get; init; }
    public string ETag { get; init; } = string.Empty;
    public string ContentType { get; init; } = "application/octet-stream";
    public DateTime LastModifiedUtc { get; init; } = DateTime.UtcNow;
    public IReadOnlyDictionary<string, string>? UserMetadata { get; init; }
    public EMinIoRetentionMode RetentionMode { get; init; } = EMinIoRetentionMode.None;
    public DateTime? RetainUntilUtc { get; init; }
    public bool LegalHoldEnabled { get; init; }
}

public sealed class MinIoRowWrapper : INpOnRowWrapper
{
    private readonly IReadOnlyDictionary<string, INpOnCell> _cells;

    public MinIoRowWrapper(MinIoObjectMetadata metadata)
    {
        _cells = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase)
        {
            ["bucket_name"] = new NpOnCell<string>(metadata.BucketName, DbType.String, "s3:string"),
            ["object_key"] = new NpOnCell<string>(metadata.ObjectKey, DbType.String, "s3:string", isPrimaryKey: true),
            ["size"] = new NpOnCell<long>(metadata.Size, DbType.Int64, "s3:int64"),
            ["etag"] = new NpOnCell<string>(metadata.ETag, DbType.String, "s3:string"),
            ["content_type"] = new NpOnCell<string>(metadata.ContentType, DbType.String, "s3:string"),
            ["last_modified_utc"] = new NpOnCell<DateTime>(metadata.LastModifiedUtc, DbType.DateTime, "s3:datetime"),
            ["retention_mode"] = new NpOnCell<string>(metadata.RetentionMode.ToString(), DbType.String, "s3:string"),
            ["retain_until_utc"] = new NpOnCell<DateTime?>(metadata.RetainUntilUtc, DbType.DateTime, "s3:datetime"),
            ["legal_hold"] = new NpOnCell<bool>(metadata.LegalHoldEnabled, DbType.Boolean, "s3:bool"),
        };
    }

    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => _cells;
}

public sealed class MinIoWrapperResult : NpOnWrapperResult, INpOnTableWrapper
{
    private readonly List<MinIoObjectMetadata> _objects = new();
    private IReadOnlyDictionary<int, INpOnRowWrapper?>? _rowWrappers;

    public byte[]? Payload { get; private set; }
    public IReadOnlyList<MinIoObjectMetadata> Objects => _objects;

    public MinIoWrapperResult()
    {
    }

    public MinIoWrapperResult SetObject(MinIoObjectMetadata metadata, byte[]? payload = null)
    {
        _objects.Clear();
        _objects.Add(metadata);
        Payload = payload;
        _rowWrappers = null;
        SetSuccess();
        return this;
    }

    public MinIoWrapperResult SetObjects(IEnumerable<MinIoObjectMetadata> items)
    {
        _objects.Clear();
        _objects.AddRange(items);
        Payload = null;
        _rowWrappers = null;
        SetSuccess();
        return this;
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers
    {
        get
        {
            if (_rowWrappers != null) return _rowWrappers;
            var dict = new Dictionary<int, INpOnRowWrapper?>(_objects.Count);
            for (int i = 0; i < _objects.Count; i++)
                dict[i] = new MinIoRowWrapper(_objects[i]);
            _rowWrappers = dict;
            return _rowWrappers;
        }
    }

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotSupportedException("Column-oriented collection wrapper is not applicable to MinIO object results.");
}
