using System.ServiceModel;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;

namespace MicroServices.Query.Service.NpOn.IQueryService;

[ServiceContract]
public interface IFldMasterService
{
    [OperationContract]
    Task<CommonResponse> ExecuteDomainAction(DomainActionCommand command);

    [OperationContract]
    Task<CommonResponse<List<TblFldRModel>>> GetExecution(TblFldExecutionCommand executionCommand);

    [OperationContract]
    Task<CommonResponse<CommandRModel?>> GetExecCommand(TblFldExecutionCommand executionCommand);

    [OperationContract]
    Task<CommonResponse<INpOnGrpcObject>> Execute(TblFldExecutionCommand executionCommand);

    [OperationContract]
    Task<CommonResponse<BulkSyncQueriesRModel?>> BulkSyncQueries(BulkSyncQueriesCommand command);
}
