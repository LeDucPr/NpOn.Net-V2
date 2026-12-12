namespace Common.Extensions.NpOn.CommonBaseDomain;

/// <summary>
/// Optional marker interface equivalent to <see cref="Attributes.SagaAttribute"/> for domain entities
/// participating in automatic Saga/OCC/Outbox persistence.
/// </summary>
public interface ISagaDomain : IBaseDomain;

/// <summary>
/// Marker interface for <c>BIGINT version_id</c> OCC entities.
/// </summary>
public interface ISagaVersionedDomain : ISagaDomain
{
    long? SagaVersion { get; set; }
}

/// <summary>
/// Marker interface for <c>UUID version_id</c> OCC entities.
/// </summary>
public interface ISagaUuidVersionedDomain : ISagaDomain
{
    Guid VersionId { get; set; }
}
