using System.Collections.Concurrent;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transfers;

namespace Common.Extensions.NpOn.BaseDbFactory.Transfers;

/// <summary>
/// Universal tabular <see cref="IDataTargetWriter"/> backed by any <see cref="IDbFactoryWrapper"/>.
/// Generates dialect-accurate DDL and parameterized write commands via <see cref="UniversalDataTransferDialect"/>.
/// </summary>
public sealed class FactoryDataTargetWriter : IDataTargetWriter
{
    private const int EmptyCount = 0;
    private const int FirstBatchIndex = 0;
    private const long ZeroRows = 0L;

    private readonly IDbFactoryWrapper _factoryWrapper;
    private readonly ConcurrentDictionary<string, byte> _ensuredTables = new(StringComparer.OrdinalIgnoreCase);

    public FactoryDataTargetWriter(IDbFactoryWrapper factoryWrapper)
    {
        _factoryWrapper = factoryWrapper ?? throw new ArgumentNullException(nameof(factoryWrapper));
    }

    public EDb DbType => _factoryWrapper.GetDbType();

    public ETransferCapability Capabilities => DbType.GetTransferCapability();

    public Task<string?> BuildCreateTableDdlAsync(
        string targetTable,
        IReadOnlyList<DataTransferColumnSchema> columns,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string? ddl = UniversalDataTransferDialect.BuildCreateTableDdl(DbType, targetTable, columns);
        return Task.FromResult(ddl);
    }

    public async Task<long> WriteBatchAsync(
        DataTransferBatch batch,
        DataTransferOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        if (!Capabilities.HasFlag(ETransferCapability.WriteTabular))
            throw new NotSupportedException($"Database '{DbType}' does not support tabular write transfer.");

        if (batch.Rows.Count == EmptyCount)
            return ZeroRows;

        if (options.AutoCreateTargetSchema
            && batch.BatchIndex == FirstBatchIndex
            && Capabilities.HasFlag(ETransferCapability.AutoSchemaDdl)
            && batch.Columns.Count > EmptyCount)
        {
            var mappedColumns = MapColumnsForTarget(batch.Columns, options);
            string? ddl = await BuildCreateTableDdlAsync(options.TargetTable, mappedColumns, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(ddl))
                await EnsureSchemaCreatedAsync(options.TargetTable, ddl, ct).ConfigureAwait(false);
        }

        var commands = UniversalDataTransferDialect.BuildWriteBatchCommands(
            DbType,
            options.TargetTable,
            batch.Rows,
            options);

        foreach (var (commandText, parameters) in commands)
        {
            ct.ThrowIfCancellationRequested();
            var dbCommand = new NpOnDbCommand(DbType, commandText, parameters);
            INpOnWrapperResult? result = await _factoryWrapper.ExecuteAsync(dbCommand).ConfigureAwait(false);
            try
            {
                if (result == null || !result.Status)
                {
                    throw new InvalidOperationException(
                        $"Failed to write batch {batch.BatchIndex} to {DbType} table '{options.TargetTable}'.");
                }
            }
            finally
            {
                result?.Dispose();
            }
        }

        return batch.Rows.Count;
    }

    internal async Task EnsureSchemaCreatedAsync(string targetTable, string ddl, CancellationToken ct)
    {
        if (!_ensuredTables.TryAdd(targetTable, byte.MinValue))
            return;

        ct.ThrowIfCancellationRequested();
        var ddlCommand = new NpOnDbCommand(DbType, ddl);
        INpOnWrapperResult? ddlResult = await _factoryWrapper.ExecuteAsync(ddlCommand).ConfigureAwait(false);
        try
        {
            if (ddlResult == null || !ddlResult.Status)
            {
                _ensuredTables.TryRemove(targetTable, out _);
                throw new InvalidOperationException(
                    $"Failed to auto-create target schema for {DbType} table '{targetTable}'.");
            }
        }
        finally
        {
            ddlResult?.Dispose();
        }
    }

    internal static IReadOnlyList<DataTransferColumnSchema> MapColumnsForTarget(
        IReadOnlyList<DataTransferColumnSchema> sourceColumns,
        DataTransferOptions options)
    {
        var mappings = options.ColumnMappings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pkSet = new HashSet<string>(options.PrimaryKeyColumns ?? [], StringComparer.OrdinalIgnoreCase);
        var mapped = new List<DataTransferColumnSchema>(sourceColumns.Count);

        foreach (var col in sourceColumns)
        {
            string targetName = mappings.TryGetValue(col.Name, out string? mappedName) && !string.IsNullOrWhiteSpace(mappedName)
                ? mappedName
                : col.Name;

            bool isPk = col.IsPrimaryKey || pkSet.Contains(col.Name) || pkSet.Contains(targetName);
            mapped.Add(new DataTransferColumnSchema(
                Name: targetName,
                ClrType: col.ClrType,
                IsNullable: !isPk && col.IsNullable,
                IsPrimaryKey: isPk));
        }

        return mapped;
    }
}
