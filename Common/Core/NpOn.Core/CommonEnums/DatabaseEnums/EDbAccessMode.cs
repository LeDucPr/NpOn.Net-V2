using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

/// <summary>
/// Runtime execution access mode used by UDAL drivers and read-replica routers.
/// </summary>
public enum EDbAccessMode : byte
{
    /// <summary>
    /// Access mode was not explicitly specified; opaque text/function commands fail safe to Primary.
    /// </summary>
    [Display(Name = "Unspecified")]
    Unspecified = 0,

    /// <summary>
    /// Pure read operation eligible for Read Replica routing or native cluster read hints.
    /// </summary>
    [Display(Name = "Read")]
    Read = 1,

    /// <summary>
    /// Write, transaction, lock, or strong-consistency primary-pinned read; always executes on Primary.
    /// </summary>
    [Display(Name = "Write")]
    Write = 2
}
