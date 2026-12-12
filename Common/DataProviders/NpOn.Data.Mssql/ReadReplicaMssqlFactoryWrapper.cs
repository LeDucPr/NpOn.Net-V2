using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.MssqlFactory;

/// <summary>
/// Opt-in Decorator wrapping a Primary <see cref="IMssqlFactoryWrapper"/> with Read-Replica routing.
/// </summary>
public sealed class ReadReplicaMssqlFactoryWrapper
    : ReadReplicaFactoryWrapperDecoratorBase<IMssqlFactoryWrapper>,
      IMssqlFactoryWrapper,
      IMssqlReadFactoryWrapper
{
    public ReadReplicaMssqlFactoryWrapper(
        IMssqlFactoryWrapper primary,
        ReadReplicaExecutor replicaExecutor)
        : base(primary, replicaExecutor)
    {
    }
}
