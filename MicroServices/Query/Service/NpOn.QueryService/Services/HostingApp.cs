namespace MicroServices.Query.Service.NpOn.QueryService.Services;

public class HostingApp(
    ILogger<HostingApp> logger
) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.QueryService AppHostedService is starting");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.QueryService AppHostedService is stopping");
        return Task.CompletedTask;
    }
}
