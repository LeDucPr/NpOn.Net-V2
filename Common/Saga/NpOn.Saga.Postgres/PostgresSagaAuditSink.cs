using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using NpgsqlTypes;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Primary PostgreSQL audit sink streaming <see cref="SagaEntityAudit"/> batches via
/// <see cref="IPostgresFactoryWrapper.BinaryCopy"/> (<c>NpgsqlBinaryImporter</c> with <c>NpgsqlDbType.Jsonb</c>).
/// </summary>
public sealed class PostgresSagaAuditSink : ISagaAuditSink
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

    private static readonly NpgsqlDbType[] AuditColumnTypes =
    [
        NpgsqlDbType.Uuid,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Bigint,
        NpgsqlDbType.Jsonb,
        NpgsqlDbType.Varchar,
        NpgsqlDbType.TimestampTz
    ];

    private readonly IPostgresFactoryWrapper? _postgresFactory;
    private readonly SagaAuditFlushOptions _options;

    public string SinkName => "PostgreSQL";
    public bool IsPrimary => true;
    public bool IsFailOpen => false;
    public bool IsEnabled => true;
    public string TargetTableName => _options.AuditTableName;

    public PostgresSagaAuditSink(
        IPostgresFactoryWrapper? postgresFactory = null,
        SagaAuditFlushOptions? options = null)
    {
        _postgresFactory = postgresFactory;
        _options = options ?? new SagaAuditFlushOptions();
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(_options.AuditTableName, nameof(SagaAuditFlushOptions.AuditTableName));
    }

    public async Task<SagaAuditSinkResult> FlushBatchAsync(
        IReadOnlyList<SagaEntityAudit> batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
            return new SagaAuditSinkResult(true);

        if (_postgresFactory == null)
        {
            return new SagaAuditSinkResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                ErrorMessage: "IPostgresFactoryWrapper is not configured.");
        }

        var rows = new object?[batch.Count][];
        for (int i = 0; i < batch.Count; i++)
        {
            var a = batch[i];
            string op = SagaAuditFlushWorker.FormatOperation(a.OperationType);
            DateTime utcCreated = a.CreatedAt.Kind == DateTimeKind.Utc
                ? a.CreatedAt
                : a.CreatedAt.ToUniversalTime();

            rows[i] =
            [
                a.SagaId,
                a.ResolvedEntityType,
                a.KeyHash,
                a.CompositeKey,
                op,
                a.FromVersion,
                a.ToVersion,
                string.IsNullOrWhiteSpace(a.ChangedFieldsJson) ? DBNull.Value : a.ChangedFieldsJson,
                string.IsNullOrWhiteSpace(a.ActorId) ? "system" : a.ActorId,
                utcCreated
            ];
        }

        using var pgResult = await _postgresFactory.BinaryCopy(
            _options.AuditTableName,
            AuditColumns,
            rows,
            AuditColumnTypes,
            cancellationToken).ConfigureAwait(false);

        if (pgResult == null || !pgResult.Status)
        {
            return new SagaAuditSinkResult(
                Status: false,
                ErrorCode: EErrorCode.AuditSinkPartialFailure,
                ErrorMessage: pgResult?.ErrorMessage ?? "PostgreSQL BinaryCopy returned failed status.",
                Exception: pgResult?.LastException);
        }

        return new SagaAuditSinkResult(true);
    }
}
