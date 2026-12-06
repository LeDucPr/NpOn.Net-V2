using System.Text;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Infrastructures.NpOn.MqttExtCm.Commands;
using Common.Infrastructures.NpOn.MqttExtCm.Connections;
using Common.Infrastructures.NpOn.MqttExtCm.Results;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using Xunit;
using NpOnMqttTopicValidator = Common.Infrastructures.NpOn.MqttExtCm.Results.MqttTopicValidator;

namespace NpOn.Core.Tests;

public class MqttDriverTests
{
    [Fact]
    public void Mqtt_EnumAndOptions_Mqtt50AndMutualTlsConfig_ShouldValidate()
    {
        Assert.True(EDb.Mqtt.IsValid());

        var emptyOpt = new MqttConnectOptions();
        Assert.False(emptyOpt.IsConnectValid());

        var opt = new MqttConnectOptions()
            .SetBroker("emqx.aiot.local", 8883)
            .SetClientId("gateway-icu-01")
            .SetCredentials("iot_ingest", "secret_pass")
            .SetMutualTls("/etc/certs/client.pfx", "pfxpass", "/etc/certs/ca.crt")
            .SetSessionOptions(cleanStart: false, sessionExpiryIntervalSeconds: 3600, keepAliveSeconds: 45)
            .SetProtocolVersion(EMqttProtocolVersion.V500);

        Assert.True(opt.IsConnectValid());
        opt.ValidateMutualTlsConfig();

        var mqttNetOpts = opt.BuildMqttNetOptions();
        Assert.Equal("gateway-icu-01", mqttNetOpts.ClientId);
        Assert.Equal(MqttProtocolVersion.V500, mqttNetOpts.ProtocolVersion);
        Assert.False(mqttNetOpts.CleanSession);
        Assert.Equal(3600u, mqttNetOpts.SessionExpiryInterval);
        Assert.Equal(TimeSpan.FromSeconds(45), mqttNetOpts.KeepAlivePeriod);

        // Invalid mTLS without client cert path
        var badMtls = new MqttConnectOptions()
            .SetBroker("emqx.aiot.local", 8883)
            .SetMutualTls("");
        Assert.False(badMtls.IsConnectValid());
        Assert.Throws<InvalidOperationException>(() => badMtls.ValidateMutualTlsConfig());
    }

    [Fact]
    public void Mqtt_QosLevelsAndMessageCommand_ShouldSupportQos012AndUserProperties()
    {
        Assert.Equal((byte)0, (byte)EMqttQosLevel.AtMostOnce);
        Assert.Equal((byte)1, (byte)EMqttQosLevel.AtLeastOnce);
        Assert.Equal((byte)2, (byte)EMqttQosLevel.ExactlyOnce);

        var cmd = new MqttMessageCommand
        {
            Operation = EMqttOperation.Publish,
            Topic = "aiot/hospital-1/icu/bed-04/vitals",
            Payload = Encoding.UTF8.GetBytes("""{"hr":76,"spo2":99}"""),
            Qos = EMqttQosLevel.ExactlyOnce,
            Retain = true,
            ContentType = "application/json",
            ResponseTopic = "aiot/hospital-1/icu/bed-04/ack",
            MessageExpiryIntervalSeconds = 120,
            UserProperties = new Dictionary<string, string>
            {
                ["tenant-id"] = "hospital-1",
                ["schema-version"] = "v2"
            }
        };

        Assert.True(cmd.IsValidCommandText);
        Assert.Equal(EDb.Mqtt, cmd.DataBaseType);
        Assert.Equal(EMqttQosLevel.ExactlyOnce, cmd.Qos);
        Assert.True(cmd.Retain);
        Assert.Equal("hospital-1", cmd.UserProperties["tenant-id"]);
    }

    [Fact]
    public void Mqtt_TopicValidator_ShouldEnforceOasisMqtt50RulesAndWildcardMatching()
    {
        // Publish topics (no wildcards allowed)
        Assert.True(NpOnMqttTopicValidator.IsValidPublishTopic("aiot/hospital-1/ecg/dev-01"));
        Assert.False(NpOnMqttTopicValidator.IsValidPublishTopic(""));
        Assert.False(NpOnMqttTopicValidator.IsValidPublishTopic("aiot/+/ecg"));
        Assert.False(NpOnMqttTopicValidator.IsValidPublishTopic("aiot/#"));
        Assert.False(NpOnMqttTopicValidator.IsValidPublishTopic("aiot/bad\0topic"));

        // Topic filters (+ and # rules)
        Assert.True(NpOnMqttTopicValidator.IsValidTopicFilter("aiot/+/ecg/#"));
        Assert.True(NpOnMqttTopicValidator.IsValidTopicFilter("#"));
        Assert.True(NpOnMqttTopicValidator.IsValidTopicFilter("aiot/hospital-1/+/vitals"));
        Assert.False(NpOnMqttTopicValidator.IsValidTopicFilter("aiot/#/vitals")); // # not last
        Assert.False(NpOnMqttTopicValidator.IsValidTopicFilter("aiot/dev+1/vitals")); // + not whole level
        Assert.False(NpOnMqttTopicValidator.IsValidTopicFilter("aiot/dev#")); // # not whole level

        // Wildcard matching
        Assert.True(NpOnMqttTopicValidator.MatchesFilter("aiot/h1/icu/bed1/vitals", "aiot/+/icu/+/vitals"));
        Assert.True(NpOnMqttTopicValidator.MatchesFilter("aiot/h1/icu/bed1/vitals", "aiot/h1/#"));
        Assert.False(NpOnMqttTopicValidator.MatchesFilter("aiot/h1/icu/bed1/vitals", "aiot/h2/#"));
        // MQTT spec 4.7.2: root wildcards must NOT match $SYS topics
        Assert.False(NpOnMqttTopicValidator.MatchesFilter("$SYS/broker/clients/connected", "#"));
        Assert.False(NpOnMqttTopicValidator.MatchesFilter("$SYS/broker/clients/connected", "+/broker/clients/connected"));
        Assert.True(NpOnMqttTopicValidator.MatchesFilter("$SYS/broker/clients/connected", "$SYS/broker/#"));
    }

    [Fact]
    public async Task Mqtt_WrapperResultAndDisconnectedDriver_ShouldBehaveCleanly()
    {
        var payload = Encoding.UTF8.GetBytes("{\"bpm\":80}");
        var wrapper = new MqttWrapperResult(
        [
            new MqttMessageRecord
            {
                Topic = "aiot/bed-01/hr",
                Qos = EMqttQosLevel.AtLeastOnce,
                Retain = false,
                ReasonCode = 0,
                ReasonString = "Success",
                Payload = payload
            }
        ]);

        Assert.True(wrapper.Status);
        Assert.Single(wrapper.Messages);
        Assert.Single(wrapper.RowWrappers);
        var row = wrapper.RowWrappers[0]!.GetRowWrapper();
        Assert.Equal("aiot/bed-01/hr", row["topic"].ValueAsObject);
        Assert.Equal((byte)1, row["qos"].ValueAsObject);
        Assert.Equal(payload.Length, row["payload_length"].ValueAsObject);

        var failWrapper = MqttWrapperResult.Fail(EDbError.MqttExecute);
        Assert.False(failWrapper.Status);

        var opt = new MqttConnectOptions().SetBroker("127.0.0.1", 1883);
        await using var driver = new MqttDriver(opt);
        var res = await driver.Execute(new MqttMessageCommand { Operation = EMqttOperation.Publish, Topic = "a/b" });
        Assert.False(res.Status);
    }
}
