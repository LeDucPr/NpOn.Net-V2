using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public interface IDataTargetWriter
{
    EDb DbType { get; }
    ETransferCapability Capabilities { get; }

    Task<string?> BuildCreateTableDdlAsync(
        string targetTable,
        IReadOnlyList<DataTransferColumnSchema> columns,
        CancellationToken ct = default);

    Task<long> WriteBatchAsync(
        DataTransferBatch batch,
        DataTransferOptions options,
        CancellationToken ct = default);
}
