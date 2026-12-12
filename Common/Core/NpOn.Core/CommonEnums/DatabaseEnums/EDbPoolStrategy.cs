using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

public enum EDbPoolStrategy : byte
{
    [Display(Name = "Bounded Factory Pool")] BoundedFactoryPool = 0,
    [Display(Name = "Native Driver Pool")] NativeDriverPool = 1,
    [Display(Name = "Multiplexed Singleton")] MultiplexedSingleton = 2,
}
