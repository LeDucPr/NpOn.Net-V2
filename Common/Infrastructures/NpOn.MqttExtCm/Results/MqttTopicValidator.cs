using System.Text;

namespace Common.Infrastructures.NpOn.MqttExtCm.Results;

/// <summary>
/// Validates MQTT 5.0 publish topics and subscription filters per OASIS MQTT 5.0 specification.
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

    public static bool MatchesFilter(string topic, string filter)
    {
        if (!IsValidPublishTopic(topic) || !IsValidTopicFilter(filter))
            return false;

        // MQTT spec 4.7.2: wildcards at root must not match $-prefixed system topics
        if (topic.StartsWith('$') && (filter.StartsWith('#') || filter.StartsWith('+')))
            return false;

        var topicLevels = topic.Split('/');
        var filterLevels = filter.Split('/');

        int t = 0, f = 0;
        while (f < filterLevels.Length)
        {
            if (filterLevels[f] == "#")
                return true;

            if (t >= topicLevels.Length)
                return false;

            if (filterLevels[f] != "+" && filterLevels[f] != topicLevels[t])
                return false;

            t++;
            f++;
        }

        return t == topicLevels.Length;
    }
}
