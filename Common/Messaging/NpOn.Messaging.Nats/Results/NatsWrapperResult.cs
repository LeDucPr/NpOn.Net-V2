using System.Data;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Infrastructures.NpOn.NatsExtCm.Results;

/// <summary>
/// Represents a NATS JetStream, KV, or ObjectStore message record returned in <see cref="NatsWrapperResult"/>.
/// </summary>
public sealed record NatsMessageRecord
{
    public string Subject { get; set; } = string.Empty;
    public string? Stream { get; set; }
    public ulong Sequence { get; set; }
    public string? Key { get; set; }
    public byte[]? Payload { get; set; }
    public bool Duplicate { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

public sealed class NatsRowWrapper : INpOnRowWrapper
{
    private readonly IReadOnlyDictionary<string, INpOnCell> _cells;

    public NatsRowWrapper(NatsMessageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _cells = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase)
        {
            ["subject"] = new NpOnCell<string>(record.Subject, DbType.String, "nats:subject", true),
            ["stream"] = new NpOnCell<string?>(record.Stream, DbType.String, "nats:string"),
            ["sequence"] = new NpOnCell<ulong>(record.Sequence, DbType.UInt64, "nats:uint64"),
            ["key"] = new NpOnCell<string?>(record.Key, DbType.String, "nats:string"),
            ["payload_length"] = new NpOnCell<int>(record.Payload?.Length ?? 0, DbType.Int32, "nats:int32"),
            ["duplicate"] = new NpOnCell<bool>(record.Duplicate, DbType.Boolean, "nats:bool"),
            ["timestamp_utc"] = new NpOnCell<DateTime>(record.TimestampUtc, DbType.DateTime, "nats:timestamp")
        };
    }

    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => _cells;
}

public sealed class NatsWrapperResult : NpOnWrapperResult, INpOnTableWrapper
{
    public IReadOnlyList<NatsMessageRecord> Records { get; }
    public byte[]? Payload { get; }
    private readonly IReadOnlyDictionary<int, INpOnRowWrapper?> _rowWrappers;

    public NatsWrapperResult(IReadOnlyList<NatsMessageRecord>? records = null, byte[]? payload = null)
    {
        Records = records ?? Array.Empty<NatsMessageRecord>();
        Payload = payload ?? (Records.Count == 1 ? Records[0].Payload : null);

        var rows = new Dictionary<int, INpOnRowWrapper?>(Records.Count);
        for (int i = 0; i < Records.Count; i++)
            rows[i] = new NatsRowWrapper(Records[i]);
        _rowWrappers = rows;
        SetSuccess();
    }

    public static NatsWrapperResult Fail(EDbError error)
    {
        var w = new NatsWrapperResult();
        w.SetFail(error);
        return w;
    }

    public static NatsWrapperResult Fail(Exception ex)
    {
        var w = new NatsWrapperResult();
        w.SetFail(ex);
        return w;
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rowWrappers;

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotSupportedException("Columnar CollectionWrappers is not applicable for NATS JetStream results.");
}
