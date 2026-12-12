using Common.Extensions.NpOn.CommonDb.DbCommands;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;

/// <summary>
/// Protobuf-serializable command parameter specification exchanged between QueryService and callers.
/// </summary>
[ProtoContract]
public sealed record NpOnDbCommandParamGrpc
{
    [ProtoMember(1)] public required string ParamName { get; set; }
    [ProtoMember(2)] public string? ParamValue { get; set; }
    [ProtoMember(3)] public int? ParamType { get; set; }

    public NpOnDbCommandParam ToDbParam(Type? enumType = null)
    {
        if (enumType != null && enumType.IsEnum && ParamType.HasValue)
        {
            var enumValue = Enum.ToObject(enumType, ParamType.Value);
            var genericType = typeof(NpOnDbCommandParam<>).MakeGenericType(enumType);
            return (NpOnDbCommandParam)Activator.CreateInstance(genericType, ParamName, ParamValue, enumValue)!;
        }

        return new NpOnDbCommandParam(ParamName, ParamValue, ParamType);
    }
}

public static class NpOnDbCommandParamGrpcExtensions
{
    public static NpOnDbCommandParam ToDbParam(this NpOnDbCommandParamGrpc gRpcParam, Type? enumType = null)
    {
        return gRpcParam.ToDbParam(enumType);
    }
}

/// <summary>
/// Protobuf-serializable list wrapper of <see cref="NpOnDbCommandParamGrpc"/> entries.
/// </summary>
[ProtoContract]
public sealed record NpOnDbCommandParamGrpcList
{
    [ProtoMember(1)]
    public List<NpOnDbCommandParamGrpc> Items { get; set; } = new();
}
