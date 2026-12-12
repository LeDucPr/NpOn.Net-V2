using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.Service.NpOn.TrackerService.RedisBroadcast.TriggersAndMessages;
using NpOn.TrackerConstant.Broadcasts;

namespace MicroServices.Tracker.Service.NpOn.TrackerService.Services;

/// <summary>
/// Hosted lifecycle service for <c>NpOn.TrackerService</c> that initializes ClickHouse schema tables
/// when ClickHouse is enabled.
/// </summary>
public sealed class HostingApp(
    ILogger<HostingApp> logger,
    IRedisBroadcastFactoryWrapper? redisBroadcastFactoryWrapper = null,
    IClickHouseFactoryWrapper? clickHouseFactoryWrapper = null
) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.TrackerService App HostedService is starting multi-threaded");

        if (clickHouseFactoryWrapper == null)
        {
            logger.LogInformation(
                "ClickHouse is disabled or IClickHouseFactoryWrapper is not registered; skipping ClickHouse schema initialization.");
            return;
        }

        bool isStartDone = await InitializeDatabaseTablesAsync(
            Path.Combine(AppContext.BaseDirectory, "SqlScripts", "init_tables_clickhouse.sql"),
            cancellationToken).ConfigureAwait(false);
        if (!isStartDone)
        {
            logger.LogCritical("NpOn.TrackerService App HostedService failed to initialize. Shutting down.");
            throw new InvalidOperationException("Critical ClickHouse table initialization failure.");
        }
    }

    private async Task<bool> RedisBroadcastMessageTrial()
    {
        if (redisBroadcastFactoryWrapper == null)
        {
            logger.LogDebug("Redis broadcast is disabled or IRedisBroadcastFactoryWrapper is not registered; skipping trial broadcast.");
            return false;
        }

        var redisMsg = new RedisBroadcastMessage<WarningRedisBroadCastMessage>
        {
            Value = new WarningRedisBroadCastMessage
            {
                MessageLog = "NpOn.TrackerService is starting",
                ServiceName = "NpOn.TrackerService",
                TrackerLogLevel = ETrackerLogLevel.Debug,
                WarningDateUtc = DateTime.UtcNow,
            },
            Channel = WarningRedisBroadcastConstant.WarningRedisBroadcastChannel,
        };

        var publishActRs = await redisBroadcastFactoryWrapper.PublishAsync(redisMsg).ConfigureAwait(false);
        bool isSuccess = publishActRs?.Status ?? false;
        if (isSuccess)
            logger.LogInformation("Successfully broadcasted start message via Redis Pub/Sub.");
        else
            logger.LogWarning("Failed to broadcast start message via Redis Pub/Sub.");
        return isSuccess;
    }

    private async Task<bool> InitializeDatabaseTablesAsync(string sqlFilePath, CancellationToken cancellationToken)
    {
        if (clickHouseFactoryWrapper == null)
        {
            return true;
        }

        if (!File.Exists(sqlFilePath))
        {
            logger.LogWarning("SQL initialization file not found at path: {Path}", sqlFilePath);
            return false;
        }

        string sqlContent = await File.ReadAllTextAsync(sqlFilePath, cancellationToken).ConfigureAwait(false);
        string[] commands = sqlContent.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string commandText in commands)
        {
            if (string.IsNullOrWhiteSpace(commandText))
                continue;

            var result = await clickHouseFactoryWrapper.Execute(new NpOnDbExecuteCommand
            {
                CommandText = commandText,
                ExecType = EExecType.Query
            }).ConfigureAwait(false);

            if (result?.Status != true)
            {
                logger.LogError("Failed to execute initialization SQL command: {CommandText}", commandText);
                throw new InvalidOperationException("Failed to initialize ClickHouse database tables.");
            }
        }

        logger.LogInformation("Database tables initialized successfully.");
        return true;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("NpOn.TrackerService AppHostedService is stopping");
        return Task.CompletedTask;
    }
}
