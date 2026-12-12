using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.MssqlFactory;

/// <summary>
/// Compile-time read-only SQL Server factory contract backed by configured Read Replicas / Always On AG ReadOnly endpoints.
/// </summary>
public interface IMssqlReadFactoryWrapper : IDbReadFactoryWrapper
{
}
