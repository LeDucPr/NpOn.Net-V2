using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;

/// <summary>
/// Compile-time read-only PostgreSQL factory contract backed by configured Read Replicas.
/// </summary>
public interface IPostgresReadFactoryWrapper : IDbReadFactoryWrapper
{
}
