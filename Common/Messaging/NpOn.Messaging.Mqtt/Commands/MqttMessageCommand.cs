using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.NpOn.MqttExtCm.Connections;

namespace Common.Infrastructures.NpOn.MqttExtCm.Commands;

public enum EMqttOperation : byte
{
    [Display(Name = "Publish")] Publish = 1,
    [Display(Name = "Subscribe")] Subscribe = 2,
    [Display(Name = "Unsubscribe")] Unsubscribe = 3,
    [Display(Name = "Ping")] Ping = 4,
}

public sealed class MqttMessageCommand : IBaseNpOnDbCommand
{
    public bool IsValidCommandText => Operation == EMqttOperation.Ping
        || !string.IsNullOrWhiteSpace(Topic)
        || !string.IsNullOrWhiteSpace(TopicFilter);
    public EDb DataBaseType => EDb.Mqtt;
    public EDbLanguage? DatabaseLanguage => EDb.Mqtt.ChooseLanguage();
    public List<INpOnDbCommandParam>? Parameters { get; set; }
    public bool IsFetchKeyInfo { get; set; }
    public EMqttOperation Operation { get; set; } = EMqttOperation.Publish;
    public string Topic { get; set; } = string.Empty;
    public string? TopicFilter { get; set; }
    public byte[]? Payload { get; set; }
    public EMqttQosLevel Qos { get; set; } = EMqttQosLevel.AtLeastOnce;
    public bool Retain { get; set; }
    public string? ContentType { get; set; } = "application/json";
    public string? ResponseTopic { get; set; }
    public byte[]? CorrelationData { get; set; }
    public uint? MessageExpiryIntervalSeconds { get; set; }
    public Dictionary<string, string>? UserProperties { get; set; }

    public static MqttMessageCommand CreatePublish(
        string topic,
        byte[] payload,
        EMqttQosLevel qos = EMqttQosLevel.AtLeastOnce,
        bool retain = false,
        Dictionary<string, string>? userProperties = null)
    {
        return new MqttMessageCommand
        {
            Operation = EMqttOperation.Publish,
            Topic = topic,
            Payload = payload,
            Qos = qos,
            Retain = retain,
            UserProperties = userProperties
        };
    }

    public static MqttMessageCommand CreateSubscribe(
        string topicFilter,
        EMqttQosLevel qos = EMqttQosLevel.AtLeastOnce)
    {
        return new MqttMessageCommand
        {
            Operation = EMqttOperation.Subscribe,
            TopicFilter = topicFilter,
            Qos = qos
        };
    }
}
