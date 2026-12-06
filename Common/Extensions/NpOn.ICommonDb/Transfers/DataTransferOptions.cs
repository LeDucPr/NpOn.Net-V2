using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public sealed class DataTransferOptions
{
    public const int DefaultPageSize = 500;

    public string SourceTable { get; init; } = string.Empty;
    public string TargetTable { get; init; } = string.Empty;
    public string? SortColumn { get; init; }
    public IReadOnlyList<string> PrimaryKeyColumns { get; init; } = [];
    public IReadOnlyDictionary<string, string> ColumnMappings { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public int PageSize { get; init; } = DefaultPageSize;
    public ERepositoryAction Action { get; init; } = ERepositoryAction.Merge;
    public bool AutoCreateTargetSchema { get; init; } = false;
    public bool FlattenNestedObjects { get; init; } = true;
    public long? MaxRows { get; init; } = null;
}
