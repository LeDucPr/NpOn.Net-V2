using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Thrown when an Optimistic Concurrency Control (OCC) conflict is detected
/// (e.g. database returned affected_rows = 0 due to version mismatch).
/// </summary>
public class SagaConcurrencyConflictException : Exception, IHasErrorCode
{
    public EErrorCode ErrorCode => EErrorCode.ConcurrencyConflict;
    public ESagaEntityType EntityType { get; }
    public string EntityTypeName { get; }
    public string EntityKey { get; }
    public long ExpectedVersion { get; }
    public long? ActualVersion { get; }
    public Guid? ExpectedVersionUuid { get; }

    public SagaConcurrencyConflictException(ESagaEntityType entityType, string entityKey, long expectedVersion)
        : base($"OCC Conflict detected for {entityType} with key '{entityKey}'. Expected version was {expectedVersion}.")
    {
        EntityType = entityType;
        EntityTypeName = entityType.ToString();
        EntityKey = entityKey;
        ExpectedVersion = expectedVersion;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }

    public SagaConcurrencyConflictException(
        string entityTypeName,
        string entityKey,
        long expectedVersion,
        long? actualVersion = null)
        : base(actualVersion.HasValue
            ? $"OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version {expectedVersion}, actual {actualVersion.Value}."
            : $"OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version was {expectedVersion}.")
    {
        EntityType = Enum.TryParse<ESagaEntityType>(entityTypeName, ignoreCase: true, out var parsed)
            ? parsed
            : ESagaEntityType.Unknown;
        EntityTypeName = string.IsNullOrWhiteSpace(entityTypeName) ? "unknown" : entityTypeName;
        EntityKey = entityKey;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }

    public SagaConcurrencyConflictException(string entityTypeName, string entityKey, Guid expectedVersionUuid)
        : base($"UUID OCC Conflict detected for '{entityTypeName}' with key '{entityKey}'. Expected version_id was {expectedVersionUuid}.")
    {
        EntityType = Enum.TryParse<ESagaEntityType>(entityTypeName, ignoreCase: true, out var parsed)
            ? parsed
            : ESagaEntityType.Unknown;
        EntityTypeName = string.IsNullOrWhiteSpace(entityTypeName) ? "unknown" : entityTypeName;
        EntityKey = entityKey;
        ExpectedVersion = 0;
        ExpectedVersionUuid = expectedVersionUuid;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }

    public SagaConcurrencyConflictException(string message) : base(message)
    {
        EntityType = ESagaEntityType.Unknown;
        EntityTypeName = ESagaEntityType.Unknown.ToString();
        EntityKey = string.Empty;
        ExpectedVersion = 0;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }

    public SagaConcurrencyConflictException(string message, Exception innerException) : base(message, innerException)
    {
        EntityType = ESagaEntityType.Unknown;
        EntityTypeName = ESagaEntityType.Unknown.ToString();
        EntityKey = string.Empty;
        ExpectedVersion = 0;
        Data["ErrorCode"] = EErrorCode.ConcurrencyConflict;
    }
}
