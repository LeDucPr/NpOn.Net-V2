using System.Collections.Concurrent;
using System.Diagnostics;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Transfers;

namespace Common.Extensions.NpOn.BaseDbFactory.Transfers;

/// <summary>
/// Hub-and-Spoke (2N = O(N)) Universal Cross-DB Data Transfer Orchestrator.
/// Routes any compatible source <see cref="IDataSourceReader"/> to any compatible target <see cref="IDataTargetWriter"/>
/// through the canonical <c>INpOnWrapperResult</c> / <c>DataTransferBatch</c> hub.
/// </summary>
public sealed class UniversalDataTransferOrchestrator
{
    private const int EmptyCount = 0;
    private const int FirstIndex = 0;
    private const long ZeroRows = 0L;

    private readonly ConcurrentDictionary<EDb, IDataSourceReader> _readers = new();
    private readonly ConcurrentDictionary<EDb, IDataTargetWriter> _writers = new();

    public UniversalDataTransferOrchestrator RegisterReader(IDataSourceReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _readers[reader.DbType] = reader;
        return this;
    }

    public UniversalDataTransferOrchestrator RegisterWriter(IDataTargetWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writers[writer.DbType] = writer;
        return this;
    }

    public bool TryGetReader(EDb dbType, out IDataSourceReader? reader) =>
        _readers.TryGetValue(dbType, out reader);

    public bool TryGetWriter(EDb dbType, out IDataTargetWriter? writer) =>
        _writers.TryGetValue(dbType, out writer);

    public Task<DataTransferReport> TransferAsync(
        EDb sourceDb,
        EDb targetDb,
        DataTransferOptions options,
        CancellationToken ct = default)
    {
        if (!_readers.TryGetValue(sourceDb, out IDataSourceReader? reader))
            throw new InvalidOperationException($"No reader registered for database '{sourceDb}'.");
        if (!_writers.TryGetValue(targetDb, out IDataTargetWriter? writer))
            throw new InvalidOperationException($"No writer registered for database '{targetDb}'.");

        return TransferAsync(reader, writer, options, ct);
    }

    public Task<DataTransferReport> TransferAsync(
        IDbFactoryWrapper source,
        IDbFactoryWrapper target,
        DataTransferOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var reader = new FactoryDataSourceReader(source);
        var writer = new FactoryDataTargetWriter(target);
        return TransferAsync(reader, writer, options, ct);
    }

    public async Task<DataTransferReport> TransferAsync(
        IDataSourceReader reader,
        IDataTargetWriter writer,
        DataTransferOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(options);

        var stopwatch = Stopwatch.StartNew();
        EDb sourceDb = reader.DbType;
        EDb targetDb = writer.DbType;
        EDbTransferCompatibility compatibility = sourceDb.CheckTransferCompatibility(targetDb);

        if (compatibility is EDbTransferCompatibility.UnsupportedSource or EDbTransferCompatibility.UnsupportedTarget)
        {
            stopwatch.Stop();
            return new DataTransferReport
            {
                SourceDb = sourceDb,
                TargetDb = targetDb,
                SourceTable = options.SourceTable,
                TargetTable = options.TargetTable,
                Compatibility = compatibility,
                TotalRowsRead = ZeroRows,
                TotalRowsWritten = ZeroRows,
                TotalBatches = EmptyCount,
                Elapsed = stopwatch.Elapsed,
                IsSkipped = true,
                SkipReason = $"Transfer from {sourceDb} to {targetDb} skipped: {compatibility.GetDisplayName()}.",
                IsSuccess = true,
                ErrorMessage = null
            };
        }

        // Security precondition: strictly validate every dynamic identifier before executing anything.
        ValidateOptionsIdentifiers(options);

        long totalRowsRead = ZeroRows;
        long totalRowsWritten = ZeroRows;
        int totalBatches = EmptyCount;
        bool schemaPrepared = false;

        try
        {
            await foreach (DataTransferBatch batch in reader.ReadBatchesAsync(options, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (!schemaPrepared
                        && options.AutoCreateTargetSchema
                        && writer.Capabilities.HasFlag(ETransferCapability.AutoSchemaDdl)
                        && batch.Columns.Count > EmptyCount)
                    {
                        var mappedColumns = FactoryDataTargetWriter.MapColumnsForTarget(batch.Columns, options);
                        string? ddl = await writer.BuildCreateTableDdlAsync(options.TargetTable, mappedColumns, ct)
                            .ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(ddl) && writer is FactoryDataTargetWriter factoryWriter)
                        {
                            await factoryWriter.EnsureSchemaCreatedAsync(options.TargetTable, ddl, ct)
                                .ConfigureAwait(false);
                        }
                        schemaPrepared = true;
                    }

                    long written = await writer.WriteBatchAsync(batch, options, ct).ConfigureAwait(false);
                    totalRowsRead += batch.Rows.Count;
                    totalRowsWritten += written;
                    totalBatches++;
                }
                finally
                {
                    batch.Result?.Dispose();
                }
            }

            stopwatch.Stop();
            return new DataTransferReport
            {
                SourceDb = sourceDb,
                TargetDb = targetDb,
                SourceTable = options.SourceTable,
                TargetTable = options.TargetTable,
                Compatibility = compatibility,
                TotalRowsRead = totalRowsRead,
                TotalRowsWritten = totalRowsWritten,
                TotalBatches = totalBatches,
                Elapsed = stopwatch.Elapsed,
                IsSkipped = false,
                SkipReason = null,
                IsSuccess = true,
                ErrorMessage = null
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new DataTransferReport
            {
                SourceDb = sourceDb,
                TargetDb = targetDb,
                SourceTable = options.SourceTable,
                TargetTable = options.TargetTable,
                Compatibility = compatibility,
                TotalRowsRead = totalRowsRead,
                TotalRowsWritten = totalRowsWritten,
                TotalBatches = totalBatches,
                Elapsed = stopwatch.Elapsed,
                IsSkipped = false,
                SkipReason = null,
                IsSuccess = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<IReadOnlyList<DataTransferReport>> TransferMatrixAsync(
        IReadOnlyList<IDbFactoryWrapper> endpoints,
        Func<EDb, EDb, DataTransferOptions> optionsFactory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(optionsFactory);

        int count = endpoints.Count;
        // Hub-and-Spoke 2N = O(N): create exactly N readers + N writers for all N*(N-1) directed pairs.
        var readers = new IDataSourceReader[count];
        var writers = new IDataTargetWriter[count];

        for (int i = FirstIndex; i < count; i++)
        {
            IDbFactoryWrapper endpoint = endpoints[i] ?? throw new ArgumentException($"Endpoint at index {i} is null.", nameof(endpoints));
            readers[i] = new FactoryDataSourceReader(endpoint);
            writers[i] = new FactoryDataTargetWriter(endpoint);
        }

        var reports = new List<DataTransferReport>(Math.Max(EmptyCount, count * (count - 1)));
        for (int i = FirstIndex; i < count; i++)
        {
            for (int j = FirstIndex; j < count; j++)
            {
                if (i == j)
                    continue;

                ct.ThrowIfCancellationRequested();
                DataTransferOptions options = optionsFactory(readers[i].DbType, writers[j].DbType);
                DataTransferReport report = await TransferAsync(readers[i], writers[j], options, ct)
                    .ConfigureAwait(false);
                reports.Add(report);
            }
        }

        return reports;
    }

    private static void ValidateOptionsIdentifiers(DataTransferOptions options)
    {
        SqlIdentifierValidator.EnsureValidIdentifier(options.SourceTable, nameof(options.SourceTable));
        SqlIdentifierValidator.EnsureValidIdentifier(options.TargetTable, nameof(options.TargetTable));

        if (!string.IsNullOrWhiteSpace(options.SortColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(options.SortColumn, nameof(options.SortColumn));

        if (options.PrimaryKeyColumns != null)
        {
            foreach (string pk in options.PrimaryKeyColumns)
                SqlIdentifierValidator.EnsureValidIdentifier(pk, nameof(options.PrimaryKeyColumns));
        }

        if (options.ColumnMappings != null)
        {
            foreach (var kvp in options.ColumnMappings)
            {
                SqlIdentifierValidator.EnsureValidIdentifier(kvp.Key, nameof(options.ColumnMappings));
                SqlIdentifierValidator.EnsureValidIdentifier(kvp.Value, nameof(options.ColumnMappings));
            }
        }
    }
}
