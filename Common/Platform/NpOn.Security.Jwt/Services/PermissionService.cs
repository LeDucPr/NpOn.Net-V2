using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Attributes;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

/// <summary>
/// Discovers MVC endpoints decorated with <see cref="PermissionControllerAttribute"/> and synchronizes
/// their permission metadata via <see cref="IPermissionControllerSyncClient"/>.
/// </summary>
public class PermissionService(
    ContextService contextService,
    IPermissionControllerSyncClient permissionSyncClient,
    IActionDescriptorCollectionProvider actionDescriptorCollectionProvider,
    ILogger<PermissionService> logger)
{
    private const int SyncBatchSize = 500;

    public async Task<bool> AutoSyncPermissionController(CancellationToken cancellationToken = default)
    {
        var endpoints = actionDescriptorCollectionProvider.ActionDescriptors.Items
            .Where(ad => ad.AttributeRouteInfo != null)
            .ToList();
        var cad = actionDescriptorCollectionProvider.ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .FirstOrDefault(descriptor => descriptor.AttributeRouteInfo != null);

        string? hostCode = cad?.ControllerTypeInfo.Assembly.GetName().Name;
        if (string.IsNullOrEmpty(hostCode))
        {
            const string err = "No ControllerActionDescriptor with AttributeRouteInfo was found.";
            logger.LogInformation(err);
            throw new InvalidOperationException(err);
        }

        var syncTasks = new List<Task<bool>>();
        Guid controllerStartVersionId = IndexerMode.CreateGuid();
        string versionIdString = controllerStartVersionId.ToString();
        var commands = new List<ControllerPermissionDescriptor>(SyncBatchSize);

        foreach (var endpoint in endpoints)
        {
            bool isAnonymousAllowed = endpoint.EndpointMetadata
                .Any(m => m.GetType() == typeof(AllowAnonymousAttribute));
            if (isAnonymousAllowed)
                continue;

            var permissionControllerAttribute = endpoint.EndpointMetadata
                .OfType<PermissionControllerAttribute>()
                .FirstOrDefault();
            if (permissionControllerAttribute == null)
                continue;

            var permissionRequiredAttribute = endpoint.EndpointMetadata
                .OfType<PermissionRequiredAttribute>()
                .FirstOrDefault();

            var action = endpoint.RouteValues["action"];
            var controller = endpoint.RouteValues["controller"];
            if (controller == null || action == null)
                continue;

            string controllerCode = contextService.GenControllerCodeFormula(hostCode, controller, action);

            if (permissionRequiredAttribute == null)
            {
                string err = $"Missing [PermissionRequired] attribute on protected endpoint '{controllerCode}'.";
                logger.LogError("{ErrorMessage}", err);
                throw new InvalidOperationException(err);
            }

            if (permissionControllerAttribute.PermissionMask == 0)
            {
                string err =
                    $"Endpoint '{controllerCode}' has [PermissionController] with zero/Unknown permission mask. Specify at least one valid permission flag.";
                logger.LogError("{ErrorMessage}", err);
                throw new InvalidOperationException(err);
            }

            commands.Add(new ControllerPermissionDescriptor
            {
                HostCode = hostCode,
                VersionId = versionIdString,
                ControllerName = controllerCode,
                Permission = permissionControllerAttribute.PermissionMask,
                Description = permissionRequiredAttribute.Description,
                RequiredPermission = permissionRequiredAttribute.PermissionMask
            });

            if (commands.Count >= SyncBatchSize)
            {
                syncTasks.Add(StartSyncPermissionWithControllerAsync(commands.ToArray(), cancellationToken));
                commands.Clear();
            }
        }

        if (commands.Count > 0)
            syncTasks.Add(StartSyncPermissionWithControllerAsync(commands.ToArray(), cancellationToken));

        logger.LogInformation("Waiting for all {TaskCount} permission sync batches to complete...", syncTasks.Count);
        bool[] syncResults = await Task.WhenAll(syncTasks).ConfigureAwait(false);
        if (syncResults.Any(ok => !ok))
        {
            logger.LogError(
                "One or more permission sync batches failed for host '{HostCode}'. Skipping ClearOldControllersVersion to prevent deleting active routes.",
                hostCode);
            return false;
        }

        logger.LogInformation("All permission sync batches completed successfully.");
        return await SyncClearPermissionWithControllerAsync(versionIdString, hostCode, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> StartSyncPermissionWithControllerAsync(
        IReadOnlyList<ControllerPermissionDescriptor> descriptors,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Starting to sync a batch of {CommandCount} permissions...", descriptors.Count);
        PermissionSyncResult reply = await permissionSyncClient
            .SyncPermissionWithControllerAsync(descriptors, cancellationToken)
            .ConfigureAwait(false);

        if (!reply.Status)
        {
            logger.LogError("Sync batch failed: {Errors}", string.Join("; ", reply.ErrorMessages));
            return false;
        }

        logger.LogInformation("Sync batch finished.");
        return true;
    }

    private async Task<bool> SyncClearPermissionWithControllerAsync(
        string currentVersionId,
        string hostCode,
        CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Starting to clear old permission versions for host '{HostCode}' except current version '{CurrentVersionId}'.",
            hostCode, currentVersionId);

        PermissionSyncResult reply = await permissionSyncClient
            .ClearOldControllersVersionAsync(hostCode, currentVersionId, cancellationToken)
            .ConfigureAwait(false);

        if (!reply.Status)
        {
            logger.LogError("ClearOldControllersVersion failed for host '{HostCode}': {Errors}",
                hostCode, string.Join("; ", reply.ErrorMessages));
            return false;
        }

        logger.LogInformation("Finished clearing old permission versions.");
        return true;
    }
}
