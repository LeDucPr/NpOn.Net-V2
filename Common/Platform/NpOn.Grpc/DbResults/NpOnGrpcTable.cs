using ProtoBuf;

namespace Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;

/// <summary>
/// Protobuf-serializable table representation supporting row and column access over gRPC.
/// </summary>
[ProtoContract]
public sealed record NpOnGrpcTable : INpOnGrpcObject
{
    [ProtoMember(1)] public Dictionary<int, NpOnGrpcRow>? Rows { get; set; }
    [ProtoMember(2)] public int TotalRow { get; set; }
    [ProtoMember(3)] public Dictionary<string, NpOnGrpcColumn>? ColumnsByName { get; set; }
    [ProtoMember(4)] public Dictionary<int, NpOnGrpcColumn>? ColumnsByIndex { get; set; }
}

public static class NpOnGrpcTableExtensions
{
    public static NpOnGrpcTable ToGrpcTable(this INpOnTableWrapper? tableWrapper)
    {
        var grpcTable = new NpOnGrpcTable
        {
            TotalRow = tableWrapper?.RowWrappers?.Count ?? 0,
            Rows = new Dictionary<int, NpOnGrpcRow>(),
            ColumnsByName = new Dictionary<string, NpOnGrpcColumn>(),
            ColumnsByIndex = new Dictionary<int, NpOnGrpcColumn>()
        };

        if (tableWrapper?.RowWrappers != null)
        {
            foreach (var kvp in tableWrapper.RowWrappers)
            {
                if (kvp.Value != null)
                {
                    grpcTable.Rows[kvp.Key] = kvp.Value.ToGrpcRow();
                }
            }
        }

        if (tableWrapper?.CollectionWrappers != null)
        {
            var colWrappersByName =
                tableWrapper.CollectionWrappers.GetColumnWrapperByColumnNames(
                    tableWrapper.CollectionWrappers.Keys.ToArray());
            var colWrappersByIndex =
                tableWrapper.CollectionWrappers.GetColumnWrapperByIndexes(
                    tableWrapper.CollectionWrappers.Keys.Select((_, i) => i).ToArray());

            int colIndex = 0;
            if (colWrappersByName != null)
            {
                foreach (var kvp in colWrappersByName)
                {
                    if (kvp.Value != null)
                    {
                        grpcTable.ColumnsByName[kvp.Key] = kvp.Value.ToGrpcColumn(kvp.Key, colIndex);
                    }
                    colIndex++;
                }
            }

            if (colWrappersByIndex != null)
            {
                foreach (var kvp in colWrappersByIndex)
                {
                    if (kvp.Value != null)
                    {
                        grpcTable.ColumnsByIndex[kvp.Key] =
                            kvp.Value.ToGrpcColumn(kvp.Value.GetColumnWrapper().First().Key.ToString(), kvp.Key);
                    }
                }
            }
        }

        return grpcTable;
    }

    public static NpOnGrpcColumn? GetColumnByName(this NpOnGrpcTable? table, string columnName)
    {
        if (table?.ColumnsByName == null || string.IsNullOrEmpty(columnName))
            return null;

        return table.ColumnsByName.GetValueOrDefault(columnName);
    }

    public static NpOnGrpcColumn? GetColumnByIndex(this NpOnGrpcTable? table, int columnIndex)
    {
        return table?.ColumnsByIndex?.GetValueOrDefault(columnIndex);
    }
}
