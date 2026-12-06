using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.MqttExtCm.Commands;
using Common.Infrastructures.NpOn.MqttExtCm.Results;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using NpOnMqttTopicValidator = Common.Infrastructures.NpOn.MqttExtCm.Results.MqttTopicValidator;

namespace Common.Infrastructures.NpOn.MqttExtCm.Connections;

public class MqttDriver : NpOnDbDriver
{
    private IMqttClient? _client;
    private readonly MqttConnectOptions _mqttOptions;

    public sealed override string Name { get; set; } = "NpOn-V2.MqttDriver";
    public sealed override string Version { get; set; } = "5.0";
    public override bool IsValidSession => _client is { IsConnected: true };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public MqttDriver(INpOnConnectOption option) : base(option)
    {
        _mqttOptions = option as MqttConnectOptions
                       ?? throw new ArgumentException($"Expected {nameof(MqttConnectOptions)}.", nameof(option));
    }

    public override object? GetConnection() => _client;

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var stale = Interlocked.Exchange(ref _client, null);
        if (stale != null)
        {
            try
            {
                stale.Dispose();
            }
            catch
            {
                // Ignore errors disposing stale MQTT client.
            }
        }

        var factory = new MqttFactory();
        var client = factory.CreateMqttClient();
        var options = _mqttOptions.BuildMqttNetOptions();
        try
        {
            await client.ConnectAsync(options, cancellationToken).ConfigureAwait(false);
            _client = client;
            Name = $"EMQX/MQTT 5.0 ({_mqttOptions.BrokerHost}:{_mqttOptions.BrokerPort})";
        }
        catch
        {
            try
            {
                client.Dispose();
            }
            catch
            {
                // Ignore dispose errors on failed connect.
            }
            throw;
        }
    }

    public override async Task DisconnectAsync()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client != null)
        {
            try
            {
                if (client.IsConnected)
                    await client.DisconnectAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore disconnect errors on dropped broker connection.
            }
            finally
            {
                try
                {
                    client.Dispose();
                }
                catch
                {
                    // Ignore dispose errors.
                }
            }
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (command is not MqttMessageCommand mqttCmd)
            return MqttWrapperResult.Fail(EDbError.Command);

        if (!IsValidSession || _client == null)
            return MqttWrapperResult.Fail(EDbError.Connection);

        try
        {
            switch (mqttCmd.Operation)
            {
                case EMqttOperation.Publish:
                {
                    if (!NpOnMqttTopicValidator.IsValidPublishTopic(mqttCmd.Topic))
                        return MqttWrapperResult.Fail(EDbError.CommandParam);

                    var msgBuilder = new MqttApplicationMessageBuilder()
                        .WithTopic(mqttCmd.Topic)
                        .WithPayload(mqttCmd.Payload ?? Array.Empty<byte>())
                        .WithQualityOfServiceLevel(MapQos(mqttCmd.Qos))
                        .WithRetainFlag(mqttCmd.Retain);

                    if (!string.IsNullOrWhiteSpace(mqttCmd.ContentType))
                        msgBuilder = msgBuilder.WithContentType(mqttCmd.ContentType);
                    if (!string.IsNullOrWhiteSpace(mqttCmd.ResponseTopic))
                        msgBuilder = msgBuilder.WithResponseTopic(mqttCmd.ResponseTopic);
                    if (mqttCmd.CorrelationData is { Length: > 0 })
                        msgBuilder = msgBuilder.WithCorrelationData(mqttCmd.CorrelationData);
                    if (mqttCmd.MessageExpiryIntervalSeconds.HasValue)
                        msgBuilder = msgBuilder.WithMessageExpiryInterval(mqttCmd.MessageExpiryIntervalSeconds.Value);
                    if (mqttCmd.UserProperties != null)
                    {
                        foreach (var kv in mqttCmd.UserProperties)
                            msgBuilder = msgBuilder.WithUserProperty(kv.Key, kv.Value);
                    }

                    var pubResult = await _client.PublishAsync(msgBuilder.Build());
                    return new MqttWrapperResult([
                        new MqttMessageRecord
                        {
                            Topic = mqttCmd.Topic,
                            Qos = mqttCmd.Qos,
                            Retain = mqttCmd.Retain,
                            ReasonCode = (int)pubResult.ReasonCode,
                            ReasonString = pubResult.ReasonString,
                            Payload = mqttCmd.Payload
                        }
                    ]);
                }

                case EMqttOperation.Subscribe:
                {
                    var filter = mqttCmd.TopicFilter ?? mqttCmd.Topic;
                    if (!NpOnMqttTopicValidator.IsValidTopicFilter(filter))
                        return MqttWrapperResult.Fail(EDbError.CommandParam);

                    var subResult = await _client.SubscribeAsync(filter, MapQos(mqttCmd.Qos));
                    var first = subResult.Items.FirstOrDefault();
                    return new MqttWrapperResult([
                        new MqttMessageRecord
                        {
                            Topic = filter,
                            Qos = mqttCmd.Qos,
                            ReasonCode = first != null ? (int)first.ResultCode : 0,
                            ReasonString = subResult.ReasonString
                        }
                    ]);
                }

                case EMqttOperation.Unsubscribe:
                {
                    var filter = mqttCmd.TopicFilter ?? mqttCmd.Topic;
                    if (!NpOnMqttTopicValidator.IsValidTopicFilter(filter))
                        return MqttWrapperResult.Fail(EDbError.CommandParam);

                    var unsubResult = await _client.UnsubscribeAsync(filter);
                    return new MqttWrapperResult([
                        new MqttMessageRecord
                        {
                            Topic = filter,
                            ReasonString = unsubResult.ReasonString
                        }
                    ]);
                }

                case EMqttOperation.Ping:
                {
                    await _client.PingAsync(CancellationToken.None);
                    return new MqttWrapperResult([new MqttMessageRecord { Topic = "$SYS/ping" }]);
                }

                default:
                    return MqttWrapperResult.Fail(EDbError.MqttExecute);
            }
        }
        catch (Exception ex)
        {
            return MqttWrapperResult.Fail(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static MqttQualityOfServiceLevel MapQos(EMqttQosLevel qos) => qos switch
    {
        EMqttQosLevel.AtMostOnce => MqttQualityOfServiceLevel.AtMostOnce,
        EMqttQosLevel.AtLeastOnce => MqttQualityOfServiceLevel.AtLeastOnce,
        EMqttQosLevel.ExactlyOnce => MqttQualityOfServiceLevel.ExactlyOnce,
        _ => MqttQualityOfServiceLevel.AtLeastOnce
    };
}
