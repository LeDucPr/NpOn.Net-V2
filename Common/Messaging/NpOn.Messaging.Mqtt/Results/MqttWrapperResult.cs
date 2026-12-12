using System.Data;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.MqttExtCm.Connections;

namespace Common.Infrastructures.NpOn.MqttExtCm.Results;

/// <summary>
/// Represents an MQTT 5.0 publish, subscribe, or acknowledgment record returned in <see cref="MqttWrapperResult"/>.
/// </summary>
public sealed record MqttMessageRecord
{
    public string Topic { get; set; } = string.Empty;
    public EMqttQosLevel Qos { get; set; } = EMqttQosLevel.AtMostOnce;
    public bool Retain { get; set; }
    public string? ReasonString { get; set; }
    public int ReasonCode { get; set; }
    public byte[]? Payload { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

public sealed class MqttRowWrapper : INpOnRowWrapper
{
    private readonly IReadOnlyDictionary<string, INpOnCell> _cells;

    public MqttRowWrapper(MqttMessageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _cells = new Dictionary<string, INpOnCell>(StringComparer.OrdinalIgnoreCase)
        {
            ["topic"] = new NpOnCell<string>(record.Topic, DbType.String, "mqtt:topic", true),
            ["qos"] = new NpOnCell<byte>((byte)record.Qos, DbType.Byte, "mqtt:qos"),
            ["retain"] = new NpOnCell<bool>(record.Retain, DbType.Boolean, "mqtt:bool"),
            ["reason_code"] = new NpOnCell<int>(record.ReasonCode, DbType.Int32, "mqtt:int32"),
            ["reason_string"] = new NpOnCell<string?>(record.ReasonString, DbType.String, "mqtt:string"),
            ["payload_length"] = new NpOnCell<int>(record.Payload?.Length ?? 0, DbType.Int32, "mqtt:int32"),
            ["timestamp_utc"] = new NpOnCell<DateTime>(record.TimestampUtc, DbType.DateTime, "mqtt:timestamp")
        };
    }

    public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => _cells;
}

public sealed class MqttWrapperResult : NpOnWrapperResult, INpOnTableWrapper
{
    public IReadOnlyList<MqttMessageRecord> Messages { get; }
    private readonly IReadOnlyDictionary<int, INpOnRowWrapper?> _rowWrappers;

    public MqttWrapperResult(IReadOnlyList<MqttMessageRecord>? messages = null)
    {
        Messages = messages ?? Array.Empty<MqttMessageRecord>();
        var rows = new Dictionary<int, INpOnRowWrapper?>(Messages.Count);
        for (int i = 0; i < Messages.Count; i++)
            rows[i] = new MqttRowWrapper(Messages[i]);
        _rowWrappers = rows;
        SetSuccess();
    }

    public static MqttWrapperResult Fail(EDbError error)
    {
        var w = new MqttWrapperResult();
        w.SetFail(error);
        return w;
    }

    public static MqttWrapperResult Fail(Exception ex)
    {
        var w = new MqttWrapperResult();
        w.SetFail(ex);
        return w;
    }

    public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rowWrappers;

    public INpOnCollectionWrapper CollectionWrappers =>
        throw new NotSupportedException("Columnar CollectionWrappers is not applicable for MQTT message results.");
}
