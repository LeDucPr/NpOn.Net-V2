using Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

namespace Common.Infrastructures.DbFactories.NpOn.MySqlFactory;

/// <summary>
/// Opt-in Decorator wrapping a Primary <see cref="IMySqlFactoryWrapper"/> with Read-Replica routing.
/// </summary>
public sealed class ReadReplicaMySqlFactoryWrapper
    : ReadReplicaFactoryWrapperDecoratorBase<IMySqlFactoryWrapper>,
      IMySqlFactoryWrapper,
      IMySqlReadFactoryWrapper
{
    public ReadReplicaMySqlFactoryWrapper(
        IMySqlFactoryWrapper primary,
        ReadReplicaExecutor replicaExecutor)
        : base(primary, replicaExecutor)
    {
    }
}
