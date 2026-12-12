using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.Saga.Reconciliation;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// ClickHouse implementation of <see cref="ISagaSnapshotDialectProvider"/> enforcing
/// <c>ReplacingMergeTree FINAL</c> and <c>is_deleted = 0</c> semantics for <see cref="MultiEngineReconciler"/>.
/// </summary>
public sealed class ClickHouseSnapshotDialectProvider : ISagaSnapshotDialectProvider
{
    public EDb Engine => EDb.ClickHouse;

    public IBaseNpOnDbCommand BuildSnapshotCommand(EngineSnapshotConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(config.TableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(config.TableName));

        string sql = config.EnforceClickHouseFinal
            ? ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
                cleanTable,
                [config.PrimaryKeyColumn, config.VersionColumn],
                config.WhereClause,
                config.VersionColumn,
                config.IsDeletedColumn,
                useArgMax: false)
            : BuildRawQuery(cleanTable, config.PrimaryKeyColumn, config.VersionColumn, config.WhereClause);

        return new NpOnDbCommand(EDb.ClickHouse, sql);
    }

    private static string BuildRawQuery(
        string cleanTable,
        string pkColumn,
        string versionColumn,
        string? whereClause)
    {
        string sql = $"SELECT {pkColumn}, {versionColumn} FROM {cleanTable}";
        if (!string.IsNullOrWhiteSpace(whereClause))
            sql += $" WHERE {whereClause}";
        return sql;
    }
}
