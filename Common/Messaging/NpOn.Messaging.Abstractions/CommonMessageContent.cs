using ProtoBuf;

namespace Common.Extensions.NpOn.CommonGrpcContract;

/// <summary>
/// Base Protobuf-serializable message payload contract shared across NpOn messaging brokers.
/// </summary>
[ProtoContract]
public abstract record CommonMessageContent
{
}
