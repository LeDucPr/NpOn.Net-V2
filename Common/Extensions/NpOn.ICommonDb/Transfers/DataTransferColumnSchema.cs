namespace Common.Extensions.NpOn.ICommonDb.Transfers;

public sealed record DataTransferColumnSchema(
    string Name,
    Type ClrType,
    bool IsNullable = true,
    bool IsPrimaryKey = false);
