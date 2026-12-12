using System.Diagnostics;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.IAccountService;

namespace MicroServices.Account.Service.NpOn.AccountService.Services;

/// <summary>
/// Hosted lifecycle service for <c>NpOn.AccountService</c>.
/// Resolves scoped dependencies via <see cref="IServiceScopeFactory"/> to prevent captive dependencies.
/// </summary>
public sealed class HostingApp(
    ILogger<HostingApp> logger,
    IServiceScopeFactory scopeFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.AccountService AppHostedService is starting multi-threaded");
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        _ = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();
        await Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.AccountService AppHostedService is stopping");
        return Task.CompletedTask;
    }

    public async Task LoginStressTest(CancellationToken cancellationToken = default)
    {
        string? testUsername = Environment.GetEnvironmentVariable("NPON_STRESS_TEST_USERNAME");
        string? testPassword = Environment.GetEnvironmentVariable("NPON_STRESS_TEST_PASSWORD");
        string testClientId = Environment.GetEnvironmentVariable("NPON_STRESS_TEST_CLIENT_ID") ?? "STRESS_TEST_CLIENT";

        if (string.IsNullOrWhiteSpace(testUsername) || string.IsNullOrWhiteSpace(testPassword))
        {
            throw new InvalidOperationException(
                "NPON_STRESS_TEST_USERNAME and NPON_STRESS_TEST_PASSWORD environment variables must be set before running LoginStressTest.");
        }

        const int totalRequests = 500;
        const int maxParallelism = 100;

        using var semaphore = new SemaphoreSlim(maxParallelism);

        int successCount = 0;
        int failCount = 0;
        int errorCount = 0;

        var tasks = Enumerable.Range(1, totalRequests).Select(async i =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                var authenticationService = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();

                var loginResponse = await authenticationService.Login(new AccountLoginQuery
                {
                    UserName = testUsername,
                    Password = testPassword,
                    AuthType = EAuthentication.WebApp,
                    ClientId = testClientId
                }).ConfigureAwait(false);

                if (loginResponse?.Data != null)
                {
                    int currentSuccess = Interlocked.Increment(ref successCount);
                    if (currentSuccess % 50 == 0)
                    {
                        logger.LogInformation("[Progress] Passed: {SuccessCount}/{TotalRequests}", currentSuccess, totalRequests);
                    }
                }
                else
                {
                    Interlocked.Increment(ref failCount);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref errorCount);
                logger.LogInformation(ex, "[Error] Request #{RequestIndex} failed: {Message}", i, ex.Message);
            }
            finally
            {
                semaphore.Release();
            }
        });

        var watch = Stopwatch.StartNew();
        await Task.WhenAll(tasks).ConfigureAwait(false);
        watch.Stop();

        logger.LogInformation(
            "Stress test completed in {ElapsedMs} ms | Success={Success} | Fail={Fail} | Error={Error} | Throughput={Throughput:F2} req/s",
            watch.ElapsedMilliseconds,
            successCount,
            failCount,
            errorCount,
            totalRequests / watch.Elapsed.TotalSeconds);
    }
}
