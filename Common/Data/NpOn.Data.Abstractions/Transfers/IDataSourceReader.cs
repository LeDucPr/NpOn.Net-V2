using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public interface IDataSourceReader
{
    EDb DbType { get; }
    ETransferCapability Capabilities { get; }
    IAsyncEnumerable<DataTransferBatch> ReadBatchesAsync(DataTransferOptions options, CancellationToken ct = default);
}
