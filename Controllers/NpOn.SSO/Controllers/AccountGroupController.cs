using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Controllers.NpOn.SSO.Requests;
using Controllers.NpOn.SSO.Validators;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.IAccountService;
using Microsoft.AspNetCore.Mvc;

namespace Controllers.NpOn.SSO.Controllers;

public class AccountGroupController(
    ILogger<AccountController> logger,
    ContextService contextService,
    IAccountGroupService accountGroupService
) : BaseSsoController(logger, contextService)
{
    private readonly ContextService _contextService = contextService;

    private bool IsCallerAdmin()
    {
        var userInfo = _contextService.UserInfo();
        if (userInfo == null)
            return false;

        var permission = (EPermission)userInfo.Permission;
        return (permission & (EPermission.Administrator | EPermission.SystemAdministrator)) != 0;
    }

    private bool IsCallerAuthorizedForLeader(Guid leaderId)
    {
        if (leaderId == Guid.Empty)
            return false;

        Guid? callerId = _contextService.GetAccountIdAsGuid();
        if (callerId.HasValue && callerId.Value != Guid.Empty && callerId.Value == leaderId)
            return true;

        return IsCallerAdmin();
    }

    [HttpPost]
    public async Task<CommonApiResponse<string>> AddOrChangeGroupAndMember(
        [FromBody] AccountGroupAddOrChangeRequest request)
    {
        return await ProcessRequest<string>(async (response) =>
        {
            var validator = AccountGroupAddOrChangeRequestValidator.ValidateRequest(request);
            if (!validator.IsValid)
            {
                response.SetFail(validator.Errors.Select(p => p.ToString()));
                return;
            }

            if (!IsCallerAuthorizedForLeader(request.Leader))
            {
                if (HttpContext != null)
                    HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                response.SetFail(EErrorCode.PermissionDeny);
                return;
            }

            Guid groupId = request.GroupId.AsDefaultGuid();
            var command = new AccountGroupAddOrChangeCommand
            {
                GroupId = groupId != Guid.Empty ? groupId : null,
                Leader = request.Leader,
                GroupName = request.GroupName,
                Members = request.Members is { Length: > 0 } ? request.Members : null,
                GroupTypes = request.GroupTypes ?? [],
            };

            var addOrChangeResponse = await accountGroupService.GroupAddOrChange(command);

            if (!addOrChangeResponse.Status)
            {
                response.SetFail("Add Or Change Group fail");
                return;
            }

            response.Data = "Add Or Change Group Success";
            response.SetSuccess();
        });
    }

    [HttpPost]
    public async Task<CommonApiResponse<string>> GroupCopy([FromBody] AccountGroupCopyRequest request)
    {
        return await ProcessRequest<string>(async (response) =>
        {
            var validator = AccountGroupCopyRequestValidator.ValidateRequest(request);
            if (!validator.IsValid)
            {
                response.SetFail(validator.Errors.Select(p => p.ToString()));
                return;
            }

            foreach (var comp in request.Components)
            {
                if (!IsCallerAuthorizedForLeader(comp.Leader))
                {
                    if (HttpContext != null)
                        HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                    response.SetFail(EErrorCode.PermissionDeny);
                    return;
                }
            }

            Guid? callerId = _contextService.GetAccountIdAsGuid();
            bool isAdmin = IsCallerAdmin();
            if (!isAdmin && (!callerId.HasValue || callerId.Value == Guid.Empty))
            {
                if (HttpContext != null)
                    HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                response.SetFail(EErrorCode.PermissionDeny);
                return;
            }

            var command = new AccountGroupCopyCommand
            {
                GroupIdNeedCopy = request.GroupIdNeedCopy,
                IsAdmin = isAdmin,
                RequesterLeader = callerId.HasValue && callerId.Value != Guid.Empty ? callerId.Value : null,
                Components = request.Components
                    .Select(x => new AccountGroupCopyComponentCommand
                    {
                        Leader = x.Leader,
                        GroupName = x.GroupName,
                        GroupTypes = x.GroupTypes,
                        MemberAdds = x.MemberAdds is { Length: > 0 } ? x.MemberAdds : null,
                        MemberExcludes = x.MemberExcludes is { Length: > 0 } ? x.MemberExcludes : null,
                    })
                    .ToArray(),
            };

            var addOrChangeResponse = await accountGroupService.GroupCopy(command);

            if (!addOrChangeResponse.Status)
            {
                if (addOrChangeResponse.ErrorCode == EErrorCode.PermissionDeny)
                {
                    if (HttpContext != null)
                        HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                    response.SetFail(EErrorCode.PermissionDeny);
                    return;
                }

                response.SetFail(addOrChangeResponse.ErrorMessages is { Count: > 0 }
                    ? addOrChangeResponse.ErrorMessages
                    : ["AccountGroup Copy fail"]);
                return;
            }

            response.Data = "Add New Groups Success";
            response.SetSuccess();
        });
    }

    [HttpPost]
    public async Task<CommonApiResponse<string>> DeleteGroupOrMember([FromBody] AccountGroupDeleteRequest request)
    {
        return await ProcessRequest<string>(async (response) =>
        {
            var validator = AccountGroupDeleteRequestValidator.ValidateRequest(request);
            if (!validator.IsValid)
            {
                response.SetFail(validator.Errors.Select(p => p.ToString()));
                return;
            }

            if (!IsCallerAuthorizedForLeader(request.Leader))
            {
                if (HttpContext != null)
                    HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                response.SetFail(EErrorCode.PermissionDeny);
                return;
            }

            var command = new AccountGroupDeleteCommand
            {
                GroupId = request.GroupId,
                Leader = request.Leader,
                GroupName = request.GroupName,
                Members = request.Members is { Length: > 0 } ? request.Members : null,
            };

            var addOrChangeResponse = await accountGroupService.GroupOrMemberDelete(command);

            if (!addOrChangeResponse.Status)
            {
                response.SetFail("(Delete Group)/(Delete Group Or Member) fail");
                return;
            }

            response.Data = "Delete Group Success";
            response.SetSuccess();
        });
    }
}