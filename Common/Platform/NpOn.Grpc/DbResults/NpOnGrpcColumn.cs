using ProtoBuf;

namespace Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;

/// <summary>
/// Protobuf-serializable column representation indexed by row number.
/// </summary>
[ProtoContract]
public sealed record NpOnGrpcColumn : INpOnGrpcObject
{
    [ProtoMember(1)] public Dictionary<int, NpOnGrpcCell> Cells { get; set; } = new();
    [ProtoMember(2)] public string ColumnName { get; set; } = string.Empty;
    [ProtoMember(3)] public int ColumnIndex { get; set; }
}

public static class NpOnGrpcColumnExtensions
{
    public static NpOnGrpcColumn ToGrpcColumn(this INpOnColumnWrapper columnWrapper, string columnName, int columnIndex)
    {
        var grpcColumn = new NpOnGrpcColumn
        {
            ColumnName = columnName,
            ColumnIndex = columnIndex
        };

        foreach (var kvp in columnWrapper.GetColumnWrapper())
        {
            grpcColumn.Cells[kvp.Key] = kvp.Value.ToGrpcCell();
        }

        return grpcColumn;
    }
}
