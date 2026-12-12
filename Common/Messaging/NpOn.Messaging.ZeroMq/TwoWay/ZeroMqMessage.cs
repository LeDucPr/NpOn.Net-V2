using Common.Extensions.NpOn.CommonMode;

namespace Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;

/// <summary>
/// Two-way ZeroMQ request/reply message envelope.
/// </summary>
public sealed record ZeroMqMessage
{
    public string MessageId { get; set; } = IndexerMode.CreateGuid().ToString();
    public string Channel { get; set; } = string.Empty;
    public string? Payload { get; set; }
    public bool IsReply { get; set; }
    public string? ErrorMessage { get; set; }

    public static ZeroMqMessage FromJson(string json)
    {
        return JsonModeWithCache.FromJson<ZeroMqMessage>(json) ?? new ZeroMqMessage();
    }

    public string ToJson()
    {
        return JsonModeWithCache.ToJson(this) ?? string.Empty;
    }
}
