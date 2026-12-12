using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public sealed class DataTransferReport
{
    public EDb SourceDb { get; init; }
    public EDb TargetDb { get; init; }
    public string SourceTable { get; init; } = string.Empty;
    public string TargetTable { get; init; } = string.Empty;
    public EDbTransferCompatibility Compatibility { get; init; }
    public long TotalRowsRead { get; init; }
    public long TotalRowsWritten { get; init; }
    public int TotalBatches { get; init; }
    public TimeSpan Elapsed { get; init; }
    public bool IsSkipped { get; init; }
    public string? SkipReason { get; init; }
    public bool IsSuccess { get; init; }
    public string? ErrorMessage { get; init; }
}
