using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.Saga.Reconciliation;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Extensions.NpOn.Saga;

public sealed class ClickHouseArchivalOptions
{
    public bool FailOpen { get; set; } = true;
    public string AuditTableName { get; set; } = "saga_entity_audit";
}

/// <summary>
/// ClickHouse OLAP archival and reconciliation plugin extensions on <see cref="ISagaPluginBuilder"/>.
/// Provides both canonical <c>UseClickHouseBinaryAudit</c> and <c>WithClickHouseAuditArchival</c> compatibility wrapper.
/// </summary>
public static class ClickHouseSagaServiceCollectionExtensions
{
    /// <summary>
    /// Registers ClickHouse binary audit archival (<see cref="ClickHouseSagaAuditSink"/>),
    /// <see cref="ClickHouseSnapshotDialectProvider"/>, and ensures <see cref="SagaAuditChannel"/>
    /// and <see cref="SagaAuditFlushWorker"/> are registered.
    /// </summary>
    public static ISagaPluginBuilder UseClickHouseBinaryAudit(
        this ISagaPluginBuilder builder,
        Action<ClickHouseArchivalOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new ClickHouseArchivalOptions();
        configure?.Invoke(options);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(
            options.AuditTableName,
            nameof(ClickHouseArchivalOptions.AuditTableName));
        builder.Services.TryAddSingleton(options);

        builder.EnsureAuditFlushWorkerRegistered(flush =>
        {
            flush.EnableClickHouseArchival = true;
            flush.ClickHouseFailOpen = options.FailOpen;
            flush.ClickHouseAuditTableName = options.AuditTableName;
        });

        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ISagaAuditSink, ClickHouseSagaAuditSink>(
            sp => new ClickHouseSagaAuditSink(
                clickHouseFactory: sp.GetService<IClickHouseFactoryWrapper>(),
                options: sp.GetRequiredService<SagaAuditFlushOptions>())));

        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ISagaSnapshotDialectProvider, ClickHouseSnapshotDialectProvider>());

        return builder;
    }

    /// <summary>
    /// Compatibility wrapper for <see cref="UseClickHouseBinaryAudit"/>.
    /// </summary>
    public static ISagaPluginBuilder WithClickHouseAuditArchival(
        this ISagaPluginBuilder builder,
        Action<ClickHouseArchivalOptions>? configure = null)
        => builder.UseClickHouseBinaryAudit(configure);
}
