using ResultsValidator = Common.Infrastructures.NpOn.MqttExtCm.Results.MqttTopicValidator;

namespace Common.Infrastructures.NpOn.MqttExtCm.Validation;

/// <summary>
/// Validates MQTT 5.0 publish topics and subscription topic filters per OASIS MQTT 5.0 §4.7.
/// Delegates core validation to <see cref="ResultsValidator"/> to keep a single source of truth.
/// </summary>
public static class MqttTopicValidator
{
    public const int MaxTopicUtf8Bytes = ResultsValidator.MaxTopicUtf8Bytes;

    public static bool IsValidPublishTopic(string? topic)
        => ResultsValidator.IsValidPublishTopic(topic);

    public static void ValidatePublishTopic(string? topic)
    {
        if (!IsValidPublishTopic(topic))
        {
            throw new ArgumentException(
                $"Invalid MQTT 5.0 publish topic '{topic}'. Wildcards (+, #), null characters, and empty topics are forbidden.",
                nameof(topic));
        }
    }

    public static bool IsValidTopicFilter(string? filter)
        => ResultsValidator.IsValidTopicFilter(filter);

    public static void ValidateTopicFilter(string? filter)
    {
        if (!IsValidTopicFilter(filter))
        {
            throw new ArgumentException($"Invalid MQTT 5.0 topic filter '{filter}'.", nameof(filter));
        }
    }

    public static bool TopicMatchesFilter(string topic, string filter)
        => ResultsValidator.MatchesFilter(topic, filter);
}
