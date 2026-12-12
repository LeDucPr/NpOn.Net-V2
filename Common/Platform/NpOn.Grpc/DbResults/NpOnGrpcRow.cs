using ProtoBuf;

namespace Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;

/// <summary>
/// Protobuf-serializable row representation keyed by column name.
/// </summary>
[ProtoContract]
public sealed record NpOnGrpcRow : INpOnGrpcObject
{
    [ProtoMember(1)] public Dictionary<string, NpOnGrpcCell> Cells { get; set; } = new();
}

public static class NpOnGrpcRowExtensions
{
    public static NpOnGrpcRow ToGrpcRow(this INpOnRowWrapper? rowWrapper)
    {
        var grpcRow = new NpOnGrpcRow();
        if (rowWrapper == null)
            return grpcRow;

        var cells = rowWrapper.GetRowWrapper();
        foreach (var kvp in cells)
        {
            grpcRow.Cells[kvp.Key] = kvp.Value.ToGrpcCell();
        }

        return grpcRow;
    }
}
