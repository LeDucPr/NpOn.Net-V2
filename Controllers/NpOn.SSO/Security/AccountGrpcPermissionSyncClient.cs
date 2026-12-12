using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonGrpcContract;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.IAccountService;

namespace Controllers.NpOn.SSO.Security;

/// <summary>
/// Code-First gRPC adapter implementing <see cref="IPermissionControllerSyncClient"/> against
/// <see cref="IAccountPermissionService"/>.
/// Registered as <c>Transient</c> so Scoped <c>GrpcHeaderConfig</c> is never captured by a Singleton.
/// </summary>
public sealed class AccountGrpcPermissionSyncClient(
    IAccountPermissionService accountPermissionService)
    : IPermissionControllerSyncClient
{
    /// <inheritdoc />
    public async Task<PermissionSyncResult> SyncPermissionWithControllerAsync(
        IReadOnlyList<ControllerPermissionDescriptor> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return new PermissionSyncResult(true, []);
        }

        var commands = new AccountPermissionControllerAddOrChangeCommand[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            ControllerPermissionDescriptor descriptor = items[i];
            commands[i] = new AccountPermissionControllerAddOrChangeCommand
            {
                HostCode = descriptor.HostCode,
                VersionId = Guid.TryParse(descriptor.VersionId, out Guid parsedVersionId)
                    ? parsedVersionId
                    : Guid.Empty,
                ControllerName = descriptor.ControllerName,
                Permission = (EPermission)descriptor.Permission,
                Description = string.IsNullOrEmpty(descriptor.Description) ? null : descriptor.Description,
                RequiredPermission = descriptor.RequiredPermission != 0
                    ? (EPermission)descriptor.RequiredPermission
                    : null
            };
        }

        CommonResponse<bool> reply = await accountPermissionService
            .SyncPermissionWithController(commands)
            .ConfigureAwait(false);

        return new PermissionSyncResult(reply.Status && reply.Data, reply.ErrorMessages?.ToArray() ?? []);
    }

    /// <inheritdoc />
    public async Task<PermissionSyncResult> ClearOldControllersVersionAsync(
        string hostCode,
        string versionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);

        CommonResponse<bool> reply = await accountPermissionService
            .ClearOldControllersVersion(
                new AccountPermissionControllerDeleteByHostCodeAndVersionIdCommand
                {
                    HostCode = hostCode,
                    VersionId = Guid.TryParse(versionId, out Guid parsedVersionId)
                        ? parsedVersionId
                        : Guid.Empty
                })
            .ConfigureAwait(false);

        return new PermissionSyncResult(reply.Status && reply.Data, reply.ErrorMessages?.ToArray() ?? []);
    }
}
