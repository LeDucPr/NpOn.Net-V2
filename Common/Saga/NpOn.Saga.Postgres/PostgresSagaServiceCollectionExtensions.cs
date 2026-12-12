using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class SagaOutboxOptions
{
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// PostgreSQL plugin extensions on <see cref="ISagaPluginBuilder"/>.
/// Provides both canonical <c>UsePostgres*</c> fluent methods and <c>WithPostgreSql*</c>/<c>WithDeltaAudit</c> compatibility wrappers.
/// </summary>
public static class PostgresSagaServiceCollectionExtensions
{
    /// <summary>
    /// Registers PostgreSQL Transactional Outbox storage, merge strategy, and options on <see cref="ISagaPluginBuilder"/>.
    /// </summary>
    public static ISagaPluginBuilder UsePostgresOutbox(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new SagaOutboxOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);

        builder.Services.TryAddSingleton<ISagaPostgresMergeStrategy, PostgresSagaMergeStrategy>();
        builder.Services.TryAddSingleton<ISagaOutboxStore>(sp => new PostgresSagaOutboxStore(
            postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
            logger: sp.GetService<ILogger<PostgresSagaOutboxStore>>()));

        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UsePostgresOutbox"/>.
    /// </summary>
    public static ISagaPluginBuilder WithPostgreSqlOutbox(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxOptions>? configure = null)
        => builder.UsePostgresOutbox(configure);

    /// <summary>
    /// Registers PostgreSQL Transactional Inbox store (<see cref="IPostgresSagaInboxStore"/> and <see cref="ISagaInboxStore"/>).
    /// </summary>
    public static ISagaPluginBuilder UsePostgresInbox(
        this ISagaPluginBuilder builder,
        Action<SagaInboxOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new SagaInboxOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);

        builder.Services.TryAddSingleton<PostgresSagaInboxStore>(sp => new PostgresSagaInboxStore(
            postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
            options: sp.GetRequiredService<SagaInboxOptions>(),
            logger: sp.GetService<ILogger<PostgresSagaInboxStore>>()));
        builder.Services.TryAddSingleton<IPostgresSagaInboxStore>(static sp => sp.GetRequiredService<PostgresSagaInboxStore>());
        builder.Services.TryAddSingleton<ISagaInboxStore>(static sp => sp.GetRequiredService<PostgresSagaInboxStore>());

        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UsePostgresInbox"/>.
    /// </summary>
    public static ISagaPluginBuilder WithPostgreSqlInbox(
        this ISagaPluginBuilder builder,
        Action<SagaInboxOptions>? configure = null)
        => builder.UsePostgresInbox(configure);

    /// <summary>
    /// Registers PostgreSQL binary COPY delta audit sink (<see cref="PostgresSagaAuditSink"/>) and ensures
    /// <see cref="SagaAuditChannel"/> and <see cref="SagaAuditFlushWorker"/> are wired.
    /// </summary>
    public static ISagaPluginBuilder UsePostgresDeltaAudit(
        this ISagaPluginBuilder builder,
        Action<SagaAuditFlushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.EnsureAuditFlushWorkerRegistered(configure);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ISagaAuditSink, PostgresSagaAuditSink>(
            sp => new PostgresSagaAuditSink(
                postgresFactory: sp.GetService<IPostgresFactoryWrapper>(),
                options: sp.GetRequiredService<SagaAuditFlushOptions>())));

        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UsePostgresDeltaAudit"/>.
    /// </summary>
    public static ISagaPluginBuilder WithDeltaAudit(
        this ISagaPluginBuilder builder,
        Action<SagaAuditFlushOptions>? configure = null)
        => builder.UsePostgresDeltaAudit(configure);
}
