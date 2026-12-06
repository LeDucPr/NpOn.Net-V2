using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public sealed class DataTransferBatch
{
    public INpOnWrapperResult Result { get; init; } = null!;
    public IReadOnlyList<INpOnRowWrapper> Rows { get; init; } = [];
    public IReadOnlyList<DataTransferColumnSchema> Columns { get; init; } = [];
    public object? NextCursor { get; init; }
    public bool HasMore { get; init; }
    public int BatchIndex { get; init; }
}
