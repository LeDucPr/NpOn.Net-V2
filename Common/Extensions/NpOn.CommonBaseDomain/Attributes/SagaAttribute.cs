using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonBaseDomain.Attributes;

/// <summary>
/// Marks a <see cref="BaseDomain"/> entity as Saga-managed for Optimistic Concurrency Control (OCC),
/// Transactional Outbox, and Delta-Only Audit.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class SagaAttribute : Attribute
{
    public bool AutoOcc { get; set; } = true;
    public bool EmitOutboxByDefault { get; set; } = true;
    public bool EmitAuditByDefault { get; set; } = true;
}

/// <summary>
/// Designates the optimistic concurrency version property or public field
/// (<c>long</c>, <c>int</c>, <c>short</c>, <c>Guid</c>, or <c>Nullable&lt;T&gt;</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaVersionAttribute(string columnName = "version_id") : Attribute
{
    public string ColumnName { get; } = string.IsNullOrWhiteSpace(columnName) ? "version_id" : columnName.Trim();
}

/// <summary>
/// Excludes sensitive or bulky fields/properties (e.g., Password, Token, RefreshToken)
/// from Outbox snapshots and Delta Audit payloads.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaIgnoreAttribute : Attribute;

/// <summary>
/// Strongly-typed masking modes for PII fields emitted into Audit and Outbox payloads.
/// </summary>
public enum ESagaMaskMode : short
{
    [Display(Name = "None")]
    None = 0,

    [Display(Name = "Keep Last 4")]
    KeepLast4 = 1,

    [Display(Name = "Redact All")]
    RedactAll = 2
}

/// <summary>
/// Applies deterministic PII masking during IL-emitted snapshot and delta extraction.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaMaskAttribute(ESagaMaskMode maskMode = ESagaMaskMode.KeepLast4) : Attribute
{
    public ESagaMaskMode MaskMode { get; } = maskMode;
}

/// <summary>
/// Strongly-typed per-field conflict/merge semantics during UDAL MERGE.
/// </summary>
public enum ESagaMergeRule : short
{
    [Display(Name = "Overwrite")]
    Overwrite = 0,

    [Display(Name = "Preserve Existing When Null")]
    PreserveExistingWhenNull = 1,

    [Display(Name = "Increment On Update")]
    IncrementOnUpdate = 2,

    [Display(Name = "Immutable On Update")]
    ImmutableOnUpdate = 3
}

/// <summary>
/// Configures per-column MERGE behavior compiled into SQL/CQL/MQL builders.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaMergeRuleAttribute(ESagaMergeRule rule = ESagaMergeRule.Overwrite) : Attribute
{
    public ESagaMergeRule Rule { get; } = rule;
}

/// <summary>
/// Overrides Outbox event naming prefix for a Saga-managed domain class.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class SagaOutboxAttribute(string eventPrefix) : Attribute
{
    public string EventPrefix { get; } = eventPrefix?.Trim() ?? string.Empty;
}
