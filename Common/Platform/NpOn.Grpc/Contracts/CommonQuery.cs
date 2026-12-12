using Common.Extensions.NpOn.CommonEnums;
using ProtoBuf;

namespace Common.Extensions.NpOn.CommonGrpcContract;

/// <summary>
/// Root gRPC query base record carrying UTC execution metadata.
/// </summary>
[ProtoContract]
[ProtoInclude(1000, typeof(CommonQuery))]
[ProtoInclude(2000, typeof(CommonAbsQuery))]
public abstract record GrpcQuery
{
    [ProtoMember(1)] public virtual DateTime QueryUtcTime { get; init; }
}

/// <summary>
/// Concrete gRPC query envelope carrying serialized payload and execution status.
/// </summary>
[ProtoContract]
public record CommonQuery : GrpcQuery
{
    [ProtoMember(1)] public virtual bool Status { get; set; }
    [ProtoMember(2)] public virtual EErrorCode? ErrorCode { get; set; }
    [ProtoMember(3)] public virtual string? Object { get; set; }
    [ProtoMember(4)] public override DateTime QueryUtcTime { get; init; }
}

/// <summary>
/// Abstract base record for microservice gRPC commands and queries.
/// </summary>
[ProtoContract]
public abstract record CommonAbsQuery : GrpcQuery
{
    [ProtoMember(1)] public abstract bool Status { get; set; }
    [ProtoMember(2)] public abstract EErrorCode? ErrorCode { get; set; }
    [ProtoMember(3)] public abstract string? Object { get; set; }
    [ProtoMember(4)] public abstract override DateTime QueryUtcTime { get; init; }
}
