using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.KafkaExtCm.Configs;
using Common.Infrastructures.NpOn.KafkaExtCm.Senders;
using Common.Infrastructures.NpOn.KafkaExtCm.Topics;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.KafkaAppExtUse;

/// <summary>
/// Configuration options for registering Kafka producer and topic infrastructure.
/// </summary>
public sealed class KafkaMessagingOptions
{
    public string? ConnectionString { get; set; }
    public string? TopicName { get; set; }
    public string? SaslUsername { get; set; }
    public string? SaslPassword { get; set; }
    public SaslMechanism SaslMechanism { get; set; } = SaslMechanism.ScramSha256;
    public int Partitions { get; set; } = 1;
    public short ReplicationFactor { get; set; } = 1;
    public bool EnsureTopicOnStartup { get; set; } = true;
}

/// <summary>
/// Dependency injection and fluent builder extensions for Kafka messaging.
/// </summary>
public static class KafkaServiceCollectionExtensions
{
    /// <summary>
    /// Registers Kafka topic configuration and producer services on the fluent messaging builder.
    /// Topic creation is deferred to hosted startup to avoid synchronous network blocking during DI setup.
    /// </summary>
    public static INpOnMessagingBuilder AddKafka(
        this INpOnMessagingBuilder builder,
        Action<KafkaMessagingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return AddKafkaCore(builder, configure);
    }

    /// <summary>
    /// Registers Kafka topic configuration and producer services using explicit parameters.
    /// </summary>
    public static INpOnMessagingBuilder AddKafka(
        this INpOnMessagingBuilder builder,
        string? kafkaConnectionString = null,
        string? topicName = null,
        string? saslUsername = null,
        string? saslPassword = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return AddKafkaCore(builder, options =>
        {
            options.ConnectionString = kafkaConnectionString;
            options.TopicName = topicName;
            options.SaslUsername = saslUsername;
            options.SaslPassword = saslPassword;
        });
    }

    private static INpOnMessagingBuilder AddKafkaCore(
        INpOnMessagingBuilder builder,
        Action<KafkaMessagingOptions>? configure)
    {

        var options = new KafkaMessagingOptions();
        configure?.Invoke(options);

        string connectionString = !string.IsNullOrWhiteSpace(options.ConnectionString)
            ? options.ConnectionString
            : EApplicationConfiguration.KafkaConnection.GetAppSettingConfig().AsDefaultString();

        string topicName = !string.IsNullOrWhiteSpace(options.TopicName)
            ? options.TopicName
            : EApplicationConfiguration.KafkaTopicName.GetAppSettingConfig().AsDefaultString();

        string saslUsername = !string.IsNullOrWhiteSpace(options.SaslUsername)
            ? options.SaslUsername
            : EApplicationConfiguration.SaslUsername.GetAppSettingConfig().AsDefaultString();

        string saslPassword = !string.IsNullOrWhiteSpace(options.SaslPassword)
            ? options.SaslPassword
            : EApplicationConfiguration.SaslPassword.GetAppSettingConfig().AsDefaultString();

        var configBuilder = new KafkaClientConfigBuilder();
        configBuilder.SetServerUrl(connectionString);
        if (!string.IsNullOrEmpty(saslUsername) && !string.IsNullOrEmpty(saslPassword))
        {
            configBuilder.SetUseSasl(saslUsername, saslPassword, options.SaslMechanism);
        }

        ClientConfig clientConfig = configBuilder.Build();
        int partitions = Math.Max(1, options.Partitions);
        short replicationFactor = Math.Max((short)1, options.ReplicationFactor);

        builder.Services.TryAddSingleton<IKafkaTopic>(_ =>
            KafkaTopic.CreateDeferred(clientConfig, topicName, partitions, replicationFactor));
        builder.Services.TryAddSingleton<IKafkaProducer, KafkaProducer>();

        if (options.EnsureTopicOnStartup && !string.IsNullOrWhiteSpace(topicName))
        {
            builder.Services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IHostedService, KafkaTopicInitializationHostedService>());
        }

        return builder;
    }

    /// <summary>
    /// Compatibility extension registering Kafka services directly on <see cref="IServiceCollection"/>.
    /// </summary>
    public static IServiceCollection AddKafka(
        this IServiceCollection services,
        string? kafkaConnectionString = null,
        string? topicName = null,
        string? saslUsername = null,
        string? saslPassword = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddNpOnMessaging().AddKafka(kafkaConnectionString, topicName, saslUsername, saslPassword);
        return services;
    }

    /// <summary>
    /// Registers Kafka services directly on <see cref="IServiceCollection"/> using an options callback.
    /// </summary>
    public static IServiceCollection AddKafka(
        this IServiceCollection services,
        Action<KafkaMessagingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddNpOnMessaging().AddKafka(configure);
        return services;
    }
}

internal sealed class KafkaTopicInitializationHostedService(
    IKafkaTopic kafkaTopic,
    ILogger<KafkaTopicInitializationHostedService>? logger = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (kafkaTopic is not KafkaTopic concreteTopic)
            return;

        try
        {
            await concreteTopic.EnsureTopicCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(
                ex,
                "Deferred Kafka topic creation check failed for '{TopicName}'.",
                concreteTopic.GetTopicName());
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
