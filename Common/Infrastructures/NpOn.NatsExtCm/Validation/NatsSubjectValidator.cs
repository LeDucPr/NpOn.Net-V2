using System.Text.RegularExpressions;

namespace Common.Infrastructures.NpOn.NatsExtCm.Validation;

/// <summary>
/// Validates NATS subjects and JetStream stream/bucket names.
/// </summary>
public static partial class NatsSubjectValidator
{
    [GeneratedRegex(@"^[a-zA-Z0-9_\-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeStreamOrBucketRegex();

    public static bool IsValidPublishSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
            return false;

        if (subject.Any(char.IsWhiteSpace))
            return false;

        var tokens = subject.Split('.');
        foreach (var token in tokens)
        {
            if (string.IsNullOrEmpty(token) || token.Contains('*') || token.Contains('>'))
                return false;
        }

        return true;
    }

    public static void ValidatePublishSubject(string? subject)
    {
        if (!IsValidPublishSubject(subject))
            throw new ArgumentException($"Invalid NATS publish subject '{subject}'.", nameof(subject));
    }

    public static bool IsValidSubscribeSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
            return false;

        if (subject.Any(char.IsWhiteSpace))
            return false;

        var tokens = subject.Split('.');
        for (int i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (string.IsNullOrEmpty(token))
                return false;

            if (token.Contains('>') && (token != ">" || i != tokens.Length - 1))
                return false;

            if (token.Contains('*') && token != "*")
                return false;
        }

        return true;
    }

    public static void ValidateSubscribeSubject(string? subject)
    {
        if (!IsValidSubscribeSubject(subject))
            throw new ArgumentException($"Invalid NATS subscribe subject '{subject}'.", nameof(subject));
    }

    public static bool IsValidStreamOrBucketName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && SafeStreamOrBucketRegex().IsMatch(name);
    }
}
