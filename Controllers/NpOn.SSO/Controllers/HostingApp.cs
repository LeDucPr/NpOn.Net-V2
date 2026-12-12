using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;

namespace Controllers.NpOn.SSO.Controllers;

/// <summary>
/// Background hosted service that synchronizes controller permission metadata on startup
/// using a scoped <see cref="PermissionService"/> instance to avoid captive dependencies.
/// </summary>
public sealed class HostingApp(
    IServiceScopeFactory scopeFactory,
    ILogger<HostingApp> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = Task.Run(async () =>
        {
            bool success = false;
            while (!success && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                    var permissionService = scope.ServiceProvider.GetRequiredService<PermissionService>();
                    success = await permissionService.AutoSyncPermissionController(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Permission controller sync attempt failed: {Message}", ex.Message);
                }

                if (!success)
                {
                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                }
            }
        }, cancellationToken);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
