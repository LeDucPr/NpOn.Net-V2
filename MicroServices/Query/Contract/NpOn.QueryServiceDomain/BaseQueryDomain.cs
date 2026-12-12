using Common.Extensions.NpOn.CommonBaseDomain;
using MicroServices.Query.Contract.NpOn.QueryServiceDomain.Domains;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceDomain;

[ProtoContract]
[ProtoInclude(100, typeof(TblMaster))]
[ProtoInclude(200, typeof(FldQueryMaster))]
public abstract record BaseQueryDomain : BaseDomain
{
    public BaseQueryDomain()
    {
    }

    #region Field Config

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    protected override void FieldMapper()
    {
        FieldMap ??= new();
    }

    #endregion Field Config
}
