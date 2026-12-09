using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;

namespace MicroServices.Account.Service.NpOn.AccountService.Services;

public class AccountGroupService(
    IPostgresFactoryWrapper baseRepository,
    IAccountGroupStorageAdapter accountGroupStorageAdapter,
    ILogger<CommonService> logger
) : CommonService(logger), IAccountGroupService
{
    public async Task<CommonResponse> GroupAddOrChange(AccountGroupAddOrChangeCommand command)
    {
        return await CommonProcess(async (response) =>
        {
            // only create one record with member = null
            if (command.GroupId == null || command.GroupId == Guid.Empty)
                command.GroupId = IndexerMode.CreateGuid();
            else
            {
                AccountGroupRModel? existedGroup =
                    (await accountGroupStorageAdapter.AccountGroupGetByGroupIds(
                        [command.GroupId.AsDefaultString()], 1, 0))?.FirstOrDefault();
                if (existedGroup == null)
                {
                    response.SetFail("AccountGroup Invalid");
                    return;
                }

                if (existedGroup.Leader != command.Leader)
                {
                    response.SetFail("Cannot Change Leader/Director");
                    return;
                }

                if (command.GroupTypes.CombineFlags() != existedGroup.GroupType)
                {
                    response.SetFail("Cannot Change GroupType");
                    return;
                }
            }

            List<AccountGroup> accountGroups = command.FromCommand();
            if (!((await baseRepository.Merge(accountGroups, true))?.Status ?? false))
            {
                string err = "AccountGroup Add fail";
                if (command.GroupId != null)
                    err = "AccountGroup Change fail";
                response.SetFail(err);
                return;
            }

            response.SetSuccess();
        });
    }

    private const int GroupCopyBatchSize = 300;
    private const int FirstPageIndex = 0;

    public async Task<CommonResponse> GroupCopy(AccountGroupCopyCommand command)
    {
        return await CommonProcess(async (response) =>
        {
            List<AccountGroupRModel> allExistedAccountGroups = [];
            for (int pageIndex = FirstPageIndex;; pageIndex++)
            {
                List<AccountGroupRModel>? existedAccountGroups =
                    await accountGroupStorageAdapter.AccountGroupGetByGroupIds(
                        [command.GroupIdNeedCopy.AsDefaultString()], GroupCopyBatchSize, pageIndex);
                if (pageIndex == FirstPageIndex && existedAccountGroups is not { Count: > 0 })
                {
                    response.SetFail("AccountGroup Invalid");
                    return;
                }

                if (existedAccountGroups is not { Count: > 0 })
                    break;

                allExistedAccountGroups.AddRange(existedAccountGroups);

                if (existedAccountGroups.Count < GroupCopyBatchSize)
                    break;
            }

            if (command.RequesterLeader.HasValue && !command.IsAdmin)
            {
                if (command.RequesterLeader.Value == Guid.Empty ||
                    !allExistedAccountGroups.All(g => g.Leader == command.RequesterLeader.Value))
                {
                    response.SetFail(EErrorCode.PermissionDeny);
                    return;
                }
            }

            List<AccountGroup>? accountGroups = command.FromCommand(
                allExistedAccountGroups.Select(x => x.Member.AsDefaultGuid()).ToArray());

            if (accountGroups is not { Count: > 0 })
            {
                response.SetFail("AccountGroup Copy Invalid");
                return;
            }

            if (!((await baseRepository.Merge(accountGroups, true))?.Status ?? false))
            {
                response.SetFail("AccountGroup Copy fail");
                return;
            }

            response.SetSuccess();
        });
    }

    public async Task<CommonResponse> Search(AccountGroupSearchQuery query)
    {
        return await CommonProcess(async (response) =>
        {
            // todo: search by account (member) / leader / group name
            response.SetSuccess();
        });
    }

    public async Task<CommonResponse> GroupOrMemberDelete(AccountGroupDeleteCommand command)
    {
        return await CommonProcess(async (response) =>
        {
            // member = null => delete all
            List<AccountGroup> accountGroups = command.FromCommand();
            // if (!(await baseRepository.Delete(accountGroups, command.Members is { Length : > 0 }))?.Status ?? false)
            if (!((await baseRepository.Delete(accountGroups))?.Status ?? false))
            {
                string err = "AccountGroup Delete fail";
                if (command.Members is { Length : > 0 })
                    err = $"AccountGroup Delete {command.Members.Length} Member fail";
                response.SetFail(err);
                return;
            }

            response.SetSuccess();
        });
    }
}