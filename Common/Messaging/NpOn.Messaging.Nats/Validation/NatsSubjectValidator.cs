using System.Text.RegularExpressions;
using ResultsValidator = Common.Infrastructures.NpOn.NatsExtCm.Results.NatsSubjectValidator;

namespace Common.Infrastructures.NpOn.NatsExtCm.Validation;

/// <summary>
/// Validates NATS subjects and JetStream stream/bucket names.
/// Delegates subject validation to <see cref="ResultsValidator"/> to keep a single source of truth.
/// </summary>
public static partial class NatsSubjectValidator
{
    [GeneratedRegex(@"^[a-zA-Z0-9_\-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeStreamOrBucketRegex();

    public static bool IsValidPublishSubject(string? subject)
        => ResultsValidator.IsValidPublishSubject(subject);

    public static void ValidatePublishSubject(string? subject)
    {
        if (!IsValidPublishSubject(subject))
        {
            throw new ArgumentException($"Invalid NATS publish subject '{subject}'.", nameof(subject));
        }
    }

    public static bool IsValidSubscribeSubject(string? subject)
        => ResultsValidator.IsValidSubjectFilter(subject);

    public static void ValidateSubscribeSubject(string? subject)
    {
        if (!IsValidSubscribeSubject(subject))
        {
            throw new ArgumentException($"Invalid NATS subscribe subject '{subject}'.", nameof(subject));
        }
    }

    public static bool IsValidStreamOrBucketName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && SafeStreamOrBucketRegex().IsMatch(name);
    }
}
