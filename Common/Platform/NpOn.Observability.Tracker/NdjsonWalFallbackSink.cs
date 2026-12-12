using System.Text;
using System.Text.Json;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Logging;

namespace Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;

/// <summary>
/// Fallback durability port invoked when primary gRPC shipping to TrackerService fails or its circuit breaker is open.
/// </summary>
public interface ITelemetryFallbackSink
{
    ValueTask<bool> WriteFallbackBatchAsync(
        ETrackerPipelineSeverity severity,
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken = default);

    Task<int> ReplayPendingAsync(
        Func<ETrackerPipelineSeverity, IReadOnlyList<TrackerTelemetryRecord>, CancellationToken, Task<bool>> shipBatchAsync,
        int maxFilesPerCycle = 10,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Rolling local NDJSON Write-Ahead Log (WAL) fallback sink.
/// Preserves all telemetry fields on disk during TrackerService outages and replays segments after recovery.
/// </summary>
public sealed class NdjsonWalFallbackSink : ITelemetryFallbackSink
{
    private const int DefaultMaxWalFiles = 200;
    private const int MaxReplayBatchSize = 250;
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly string _walDirectory;
    private readonly int _maxWalFiles;
    private readonly ILogger<NdjsonWalFallbackSink> _logger;
    private readonly SemaphoreSlim _ioGate = new(1, 1);

    public NdjsonWalFallbackSink(
        TrackerPipelineOptions options,
        ILogger<NdjsonWalFallbackSink> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _walDirectory = string.IsNullOrWhiteSpace(options.WalDirectory)
            ? Path.Combine(Path.GetTempPath(), "npon-telemetry-wal")
            : options.WalDirectory;
        _maxWalFiles = options.MaxWalFiles > 0 ? options.MaxWalFiles : DefaultMaxWalFiles;
    }

    public string WalDirectory => _walDirectory;

    public async ValueTask<bool> WriteFallbackBatchAsync(
        ETrackerPipelineSeverity severity,
        IReadOnlyList<TrackerTelemetryRecord> batch,
        CancellationToken cancellationToken = default)
    {
        if (batch.Count == 0)
            return true;

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_walDirectory);
            EnforceRetentionLocked(severity);

            string fileName = $"wal_{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}_{(int)severity}_{IndexerMode.CreateHexGuidString()}.ndjson";
            string tempPath = Path.Combine(_walDirectory, fileName + ".tmp");
            string finalPath = Path.Combine(_walDirectory, fileName);

            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    string jsonLine = JsonSerializer.Serialize(batch[i], SerializerOptions);
                    await writer.WriteLineAsync(jsonLine.AsMemory(), cancellationToken).ConfigureAwait(false);
                }

                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, finalPath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "NdjsonWalFallbackSink failed to spool {Count} records to {Dir}.", batch.Count, _walDirectory);
            return false;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task<int> ReplayPendingAsync(
        Func<ETrackerPipelineSeverity, IReadOnlyList<TrackerTelemetryRecord>, CancellationToken, Task<bool>> shipBatchAsync,
        int maxFilesPerCycle = 10,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_walDirectory))
            return 0;

        string[] files;
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            files = Directory.GetFiles(_walDirectory, "wal_*.ndjson", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
        }
        finally
        {
            _ioGate.Release();
        }

        if (files.Length == 0)
            return 0;

        int totalReplayed = 0;
        int processedFiles = 0;

        foreach (string filePath in files)
        {
            if (cancellationToken.IsCancellationRequested || processedFiles >= maxFilesPerCycle)
                break;

            processedFiles++;
            var records = new List<TrackerTelemetryRecord>();
            try
            {
                string[] lines = await File.ReadAllLinesAsync(filePath, cancellationToken).ConfigureAwait(false);
                foreach (string line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    var record = JsonSerializer.Deserialize<TrackerTelemetryRecord>(line, SerializerOptions);
                    if (record != null)
                        records.Add(record);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read corrupt WAL segment {FilePath}; removing.", filePath);
                TryDeleteFile(filePath);
                continue;
            }

            if (records.Count == 0)
            {
                TryDeleteFile(filePath);
                continue;
            }

            ETrackerPipelineSeverity severity = records[0].SeverityBucket;
            bool allChunksShipped = true;

            for (int offset = 0; offset < records.Count; offset += MaxReplayBatchSize)
            {
                int count = Math.Min(MaxReplayBatchSize, records.Count - offset);
                var slice = records.GetRange(offset, count);
                bool shipped = await shipBatchAsync(severity, slice, cancellationToken).ConfigureAwait(false);
                if (!shipped)
                {
                    allChunksShipped = false;
                    break;
                }
            }

            if (allChunksShipped)
            {
                TryDeleteFile(filePath);
                totalReplayed += records.Count;
            }
            else
            {
                break;
            }
        }

        return totalReplayed;
    }

    private void EnforceRetentionLocked(ETrackerPipelineSeverity severity)
    {
        string pattern = $"wal_*_{(int)severity}_*.ndjson";
        string[] existing = Directory.GetFiles(_walDirectory, pattern, SearchOption.TopDirectoryOnly);
        if (existing.Length < _maxWalFiles)
            return;

        Array.Sort(existing, StringComparer.Ordinal);
        int toRemove = existing.Length - _maxWalFiles + 1;
        for (int i = 0; i < toRemove && i < existing.Length; i++)
        {
            TryDeleteFile(existing[i]);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup race.
        }
    }
}
