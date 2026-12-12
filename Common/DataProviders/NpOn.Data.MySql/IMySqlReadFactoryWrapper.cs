using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.MySqlFactory;

/// <summary>
/// Compile-time read-only MySQL factory contract backed by configured Read Replicas.
/// </summary>
public interface IMySqlReadFactoryWrapper : IDbReadFactoryWrapper
{
}
