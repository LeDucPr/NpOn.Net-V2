using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;

/// <summary>
/// Query to resolve a registered command specification by composite (Code, DbType) or TblMasterId.
/// </summary>
[ProtoContract]
public sealed record TblFldExecutionCommand : BaseQueryCommand
{
    public TblFldExecutionCommand()
    {
    }

    public TblFldExecutionCommand(string code)
    {
        Code = code;
    }

    public TblFldExecutionCommand(string code, EDb dbType)
    {
        Code = code;
        DbType = dbType;
    }

    [ProtoMember(1)] public string? TblMaterId { get; set; }
    [ProtoMember(2)] public string? Code { get; set; }
    [ProtoMember(3)] public TblFldExecutionParamCommand[]? ExecParams { get; set; }
    [ProtoMember(4)] public EDb? DbType { get; set; }
}

/// <summary>
/// Named parameter entry used inside <see cref="TblFldExecutionCommand"/>.
/// </summary>
[ProtoContract]
public sealed record TblFldExecutionParamCommand
{
    public TblFldExecutionParamCommand()
    {
    }

    public TblFldExecutionParamCommand(string paramName)
    {
        ParamName = paramName;
    }

    [ProtoMember(1)] public required string ParamName { get; set; }
}
