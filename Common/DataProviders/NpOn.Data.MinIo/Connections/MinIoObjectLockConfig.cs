using System.ComponentModel.DataAnnotations;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Connections;

public enum EMinIoRetentionMode : byte
{
    [Display(Name = "None")] None = 0,
    [Display(Name = "Governance")] Governance = 1,
    [Display(Name = "Compliance")] Compliance = 2,
}

/// <summary>
/// S3 Object Lock (WORM) retention configuration supporting HIPAA 7-10 year immutable archival.
/// </summary>
public sealed class MinIoObjectLockConfig
{
    public const int HipaaMinRetentionYears = 7;
    public const int HipaaMaxRetentionYears = 10;

    public EMinIoRetentionMode Mode { get; set; } = EMinIoRetentionMode.Compliance;
    public int RetentionYears { get; set; } = HipaaMinRetentionYears;
    public bool LegalHoldEnabled { get; set; } = false;

    public DateTime ComputeRetainUntilDateUtc(DateTime? fromUtc = null)
    {
        if (RetentionYears <= 0)
            throw new ArgumentOutOfRangeException(nameof(RetentionYears), "RetentionYears must be positive.");

        var baseTime = (fromUtc ?? DateTime.UtcNow).ToUniversalTime();
        return baseTime.AddYears(RetentionYears);
    }

    public bool IsHipaaWormCompliant()
    {
        return Mode == EMinIoRetentionMode.Compliance
               && RetentionYears >= HipaaMinRetentionYears
               && RetentionYears <= HipaaMaxRetentionYears;
    }

    public void ValidateHipaaWormCompliance()
    {
        if (Mode != EMinIoRetentionMode.Compliance)
            throw new InvalidOperationException(
                $"HIPAA WORM archival requires {nameof(EMinIoRetentionMode.Compliance)} mode, got {Mode}.");

        if (RetentionYears < HipaaMinRetentionYears || RetentionYears > HipaaMaxRetentionYears)
            throw new ArgumentOutOfRangeException(
                nameof(RetentionYears),
                $"HIPAA WORM retention must be between {HipaaMinRetentionYears} and {HipaaMaxRetentionYears} years, got {RetentionYears}.");
    }
}
