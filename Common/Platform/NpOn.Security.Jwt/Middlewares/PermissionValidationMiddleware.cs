using System.Globalization;
using System.Security.Claims;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Attributes;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Middlewares;

/// <summary>
/// Enforces controller-level bitwise permissions and per-account exception overrides.
/// </summary>
public class PermissionValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ContextService contextService, AuthenService authenService)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint == null)
        {
            await next(context);
            return;
        }

        bool isAnonymousAllowed = endpoint.Metadata.Any(m => m.GetType() == typeof(AllowAnonymousAttribute));
        if (isAnonymousAllowed)
        {
            await next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var permissionControllerAttribute = endpoint.Metadata
            .OfType<PermissionControllerAttribute>()
            .FirstOrDefault();
        if (permissionControllerAttribute == null)
        {
            await next(context);
            return;
        }

        var identity = context.User.Identity as ClaimsIdentity;
        string? rawPermission = identity?.FindFirst(SecurityClaimConstants.Permission)?.Value;
        long permissionMask = 0;
        if (!string.IsNullOrWhiteSpace(rawPermission))
        {
            long.TryParse(rawPermission, NumberStyles.Integer, CultureInfo.InvariantCulture, out permissionMask);
        }

        var pmsRequired = endpoint.Metadata
            .OfType<PermissionRequiredAttribute>()
            .FirstOrDefault();
        if (pmsRequired == null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var cad = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
        string? hostCode = cad?.ControllerTypeInfo.Assembly.GetName().Name;
        string? controller = null;
        string? action = null;
        if (cad != null)
        {
            cad.RouteValues.TryGetValue("controller", out controller);
            cad.RouteValues.TryGetValue("action", out action);
        }
        if (string.IsNullOrWhiteSpace(hostCode) ||
            string.IsNullOrWhiteSpace(controller) ||
            string.IsNullOrWhiteSpace(action))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        string accountId = contextService.GetAccountIdAsString().AsDefaultString();
        string accessControllerCode = contextService.GenControllerCodeFormula(hostCode, controller, action);

        bool isHasBasePermission =
            permissionControllerAttribute.IsHasPermission(permissionMask) &&
            pmsRequired.IsHasPermission(permissionMask);
        bool isHasPermission = await authenService.CheckLogonPermissionExceptionControllers(
            accountId, accessControllerCode, isHasBasePermission, context.RequestAborted);

        if (isHasPermission)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
    }
}

public static class PermissionValidationMiddlewareExtensions
{
    public static IApplicationBuilder UsePermissionValidation(this IApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseMiddleware<PermissionValidationMiddleware>();
    }
}
