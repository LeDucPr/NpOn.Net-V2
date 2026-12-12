using ProtoBuf;

namespace Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;

/// <summary>
/// Polymorphic Protobuf contract for tabular gRPC database transport objects.
/// </summary>
[ProtoContract]
[ProtoInclude(100, typeof(NpOnGrpcCell))]
[ProtoInclude(200, typeof(NpOnGrpcColumn))]
[ProtoInclude(300, typeof(NpOnGrpcRow))]
[ProtoInclude(400, typeof(NpOnGrpcTable))]
public interface INpOnGrpcObject
{
}
