using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

[Flags]
public enum ETransferCapability : uint
{
    [Display(Name = "None")] None = 0,
    [Display(Name = "Read Tabular")] ReadTabular = 1 << 0,
    [Display(Name = "Write Tabular")] WriteTabular = 1 << 1,
    [Display(Name = "Merge Upsert")] MergeUpsert = 1 << 2,
    [Display(Name = "Batch Write")] BatchWrite = 1 << 3,
    [Display(Name = "Auto Schema DDL")] AutoSchemaDdl = 1 << 4,
    [Display(Name = "Document Flatten")] DocumentFlatten = 1 << 5,
    [Display(Name = "Stream Only")] StreamOnly = 1 << 6,
}

public enum EDbTransferCompatibility : byte
{
    [Display(Name = "Supported")] Supported = 1,
    [Display(Name = "Conditional With Flatten")] ConditionalWithFlatten = 2,
    [Display(Name = "Unsupported Source")] UnsupportedSource = 3,
    [Display(Name = "Unsupported Target")] UnsupportedTarget = 4,
}
