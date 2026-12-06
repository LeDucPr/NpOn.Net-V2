using System.Text;

namespace Common.Infrastructures.NpOn.MqttExtCm.Validation;

/// <summary>
/// Validates MQTT 5.0 publish topics and subscription topic filters per OASIS MQTT 5.0 §4.7.
/// </summary>
public static class MqttTopicValidator
{
    public const int MaxTopicUtf8Bytes = 65535;

    public static bool IsValidPublishTopic(string? topic)
    {
        if (string.IsNullOrEmpty(topic))
            return false;

        if (Encoding.UTF8.GetByteCount(topic) > MaxTopicUtf8Bytes)
            return false;

        if (topic.Contains('\0') || topic.Contains('+') || topic.Contains('#'))
            return false;

        return true;
    }

    public static void ValidatePublishTopic(string? topic)
    {
        if (!IsValidPublishTopic(topic))
            throw new ArgumentException(
                $"Invalid MQTT 5.0 publish topic '{topic}'. Wildcards (+, #), null characters, and empty topics are forbidden.",
                nameof(topic));
    }

    public static bool IsValidTopicFilter(string? filter)
    {
        if (string.IsNullOrEmpty(filter))
            return false;

        if (Encoding.UTF8.GetByteCount(filter) > MaxTopicUtf8Bytes)
            return false;

        if (filter.Contains('\0'))
            return false;

        var levels = filter.Split('/');
        for (int i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            if (level.Contains('#'))
            {
                if (level != "#" || i != levels.Length - 1)
                    return false;
            }
            if (level.Contains('+') && level != "+")
            {
                return false;
            }
        }

        return true;
    }

    public static void ValidateTopicFilter(string? filter)
    {
        if (!IsValidTopicFilter(filter))
            throw new ArgumentException($"Invalid MQTT 5.0 topic filter '{filter}'.", nameof(filter));
    }

    public static bool TopicMatchesFilter(string topic, string filter)
    {
        if (!IsValidPublishTopic(topic) || !IsValidTopicFilter(filter))
            return false;

        if (topic.StartsWith('$') && (filter.StartsWith('+') || filter.StartsWith('#')))
            return false;

        var topicLevels = topic.Split('/');
        var filterLevels = filter.Split('/');

        int ti = 0;
        int fi = 0;
        while (fi < filterLevels.Length)
        {
            var f = filterLevels[fi];
            if (f == "#")
                return true;

            if (ti >= topicLevels.Length)
                return false;

            if (f != "+" && !string.Equals(f, topicLevels[ti], StringComparison.Ordinal))
                return false;

            ti++;
            fi++;
        }

        return ti == topicLevels.Length;
    }
}
