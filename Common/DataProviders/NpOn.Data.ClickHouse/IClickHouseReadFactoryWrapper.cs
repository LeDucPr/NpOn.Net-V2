using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;

/// <summary>
/// Compile-time read-only ClickHouse factory contract backed by configured Read Replica HTTP endpoints.
/// </summary>
public interface IClickHouseReadFactoryWrapper : IDbReadFactoryWrapper
{
}
