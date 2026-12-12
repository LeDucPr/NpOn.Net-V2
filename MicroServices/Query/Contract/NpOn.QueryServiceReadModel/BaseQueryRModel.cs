using Common.Extensions.NpOn.HandleFlow;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using ProtoBuf;

namespace MicroServices.Query.Contract.NpOn.QueryServiceReadModel;

[ProtoContract]
[ProtoInclude(100, typeof(TblFldRModel))]
[ProtoInclude(200, typeof(CommandRModel))]
[ProtoInclude(300, typeof(BulkSyncQueriesRModel))]
public abstract record BaseQueryRModel : BaseCtrl
{
    #region Field Config
    [ProtoMember(1)] public override Dictionary<string, string>? FieldMap { get; protected set; }
    protected override void FieldMapper()
    {
        FieldMap ??= new();
    }

    #endregion Field Config
}
