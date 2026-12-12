using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Secondary ClickHouse RowBinary OLAP archival sink implementing <see cref="ISagaAuditSink"/>.
/// Streams 10-column audit batches via <see cref="IClickHouseFactoryWrapper.BulkCopy(INpOnTableWrapper, string, CancellationToken)"/>.
/// </summary>
public sealed class ClickHouseSagaAuditSink : ISagaAuditSink
{
    private static readonly string[] AuditColumns =
    [
        "saga_id",
        "entity_type",
        "key_hash",
        "composite_key",
        "operation",
        "from_version",
        "to_version",
        "changed_fields_json",
        "actor_id",
        "created_at"
    ];

    private static readonly IReadOnlyDictionary<string, int> AuditColumnIndexMap = CreateAuditColumnIndexMap();
    private static readonly IReadOnlyDictionary<int, INpOnRowWrapper?> EmptyRowWrappers =
        new Dictionary<int, INpOnRowWrapper?>(0);

    private static Dictionary<string, int> CreateAuditColumnIndexMap()
    {
        var map = new Dictionary<string, int>(AuditColumns.Length, StringComparer.Ordinal);
        for (int i = 0; i < AuditColumns.Length; i++)
        {
            map[AuditColumns[i]] = i;
        }
        return map;
    }

    private sealed class SagaAuditTableWrapper(IReadOnlyList<object[]> rawData) : INpOnTableWrapper
    {
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => EmptyRowWrappers;
        public INpOnCollectionWrapper CollectionWrappers =>
            throw new NotSupportedException("SagaAuditTableWrapper supports fast-path NameToIndexMap and RawData only.");
        public IReadOnlyDictionary<string, int>? NameToIndexMap => AuditColumnIndexMap;
        public IReadOnlyList<object[]>? RawData => rawData;
    }

    private readonly IClickHouseFactoryWrapper? _clickHouseFactory;
    private readonly SagaAuditFlushOptions _options;

    public string SinkName => "ClickHouse";
    public bool IsPrimary => false;
    public bool IsFailOpen => _options.ClickHouseFailOpen;
    public bool IsEnabled => _options.EnableClickHouseArchival && _clickHouseFactory != null;
    public string TargetTableName => _options.ClickHouseAuditTableName;

    public ClickHouseSagaAuditSink(
        IClickHouseFactoryWrapper? clickHouseFactory = null,
        SagaAuditFlushOptions? options = null)
    {
        _clickHouseFactory = clickHouseFactory;
        _options = options ?? new SagaAuditFlushOptions();
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(
            _options.ClickHouseAuditTableName,
            nameof(SagaAuditFlushOptions.ClickHouseAuditTableName));
    }

    public async Task<SagaAuditSinkResult> FlushBatchAsync(
        IReadOnlyList<SagaEntityAudit> batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (_clickHouseFactory == null || batch.Count == 0)
            return new SagaAuditSinkResult(true);

        cancellationToken.ThrowIfCancellationRequested();

        var chRows = new object[batch.Count][];
        for (int i = 0; i < batch.Count; i++)
        {
            var a = batch[i];
            DateTime utcCreated = a.CreatedAt.Kind == DateTimeKind.Utc
                ? a.CreatedAt
                : a.CreatedAt.ToUniversalTime();

            chRows[i] =
            [
                a.SagaId,
                string.IsNullOrWhiteSpace(a.ResolvedEntityType) ? "unknown" : a.ResolvedEntityType,
                a.KeyHash,
                a.CompositeKey ?? string.Empty,
                SagaAuditFlushWorker.FormatOperation(a.OperationType),
                a.FromVersion,
                a.ToVersion,
                string.IsNullOrWhiteSpace(a.ChangedFieldsJson) ? string.Empty : a.ChangedFieldsJson,
                string.IsNullOrWhiteSpace(a.ActorId) ? "system" : a.ActorId,
                utcCreated
            ];
        }

        var tableWrapper = new SagaAuditTableWrapper(chRows);
        using var chResult = await _clickHouseFactory
            .BulkCopy(tableWrapper, _options.ClickHouseAuditTableName, cancellationToken)
            .ConfigureAwait(false);

        if (chResult == null || !chResult.Status)
        {
            if (cancellationToken.IsCancellationRequested)
                cancellationToken.ThrowIfCancellationRequested();

            var wrapperResult = chResult as NpOnWrapperResult;
            string errorDetail = wrapperResult?.ErrorMessage
                ?? wrapperResult?.LastException?.Message
                ?? "ClickHouse BulkCopy returned failed status.";

            return new SagaAuditSinkResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                ErrorMessage: errorDetail,
                Exception: wrapperResult?.LastException);
        }

        return new SagaAuditSinkResult(true);
    }
}
