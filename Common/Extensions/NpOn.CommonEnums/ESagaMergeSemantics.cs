using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums;

/// <summary>
/// Strongly-typed native MERGE / Upsert / CAS semantics supported by a UDAL database engine.
/// </summary>
public enum ESagaMergeSemantics : short
{
    [Display(Name = "Unsupported")]
    Unsupported = 0,

    [Display(Name = "Atomic Upsert Returning")]
    AtomicUpsertReturning = 1,

    [Display(Name = "Atomic Merge Output")]
    AtomicMergeOutput = 2,

    [Display(Name = "Conditional Upsert With Pre-Read")]
    ConditionalUpsertWithPreRead = 3,

    [Display(Name = "Append-Only Versioned")]
    AppendOnlyVersioned = 4,

    [Display(Name = "Lightweight Transaction CAS")]
    LightweightTransactionCas = 5,

    [Display(Name = "Staging Transaction Upsert")]
    StagingTransactionUpsert = 6,

    [Display(Name = "Document BulkWrite CAS")]
    DocumentBulkWriteCas = 7
}
