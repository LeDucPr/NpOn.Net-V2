using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums;

/// <summary>
/// Processing states for <c>public.saga_outbox.status</c> matching <c>V001__saga_core.sql</c>.
/// </summary>
public enum ESagaOutboxStatus : short
{
    [Display(Name = "New")]
    New = 0,

    [Display(Name = "Processing")]
    Processing = 1,

    [Display(Name = "Published")]
    Published = 2,

    [Display(Name = "Failed")]
    Failed = 3,

    [Display(Name = "Pending DLQ")]
    PendingDlq = 4,

    [Display(Name = "Dead Letter")]
    DeadLetter = 5
}

/// <summary>
/// Resolution states for <c>public.saga_inbox_dead_letter.status</c>.
/// </summary>
public enum ESagaDeadLetterStatus : short
{
    [Display(Name = "Unresolved")]
    Unresolved = 0,

    [Display(Name = "Resolved")]
    Resolved = 1,

    [Display(Name = "Replayed")]
    Replayed = 2,

    [Display(Name = "Ignored")]
    Ignored = 3
}

public static class SagaStatusDbValueExtensions
{
    public static string ToDbStatus(this ESagaOutboxStatus status) => status switch
    {
        ESagaOutboxStatus.New => "NEW",
        ESagaOutboxStatus.Processing => "PROCESSING",
        ESagaOutboxStatus.Published => "PUBLISHED",
        ESagaOutboxStatus.Failed => "FAILED",
        ESagaOutboxStatus.PendingDlq => "PENDING_DLQ",
        ESagaOutboxStatus.DeadLetter => "DEAD_LETTER",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static string ToDbStatus(this ESagaDeadLetterStatus status) => status switch
    {
        ESagaDeadLetterStatus.Unresolved => "UNRESOLVED",
        ESagaDeadLetterStatus.Resolved => "RESOLVED",
        ESagaDeadLetterStatus.Replayed => "REPLAYED",
        ESagaDeadLetterStatus.Ignored => "IGNORED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };
}
