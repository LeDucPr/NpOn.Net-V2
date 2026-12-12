using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

/// <summary>
/// Declarative query access classification persisted in QueryService <c>tblmaster.access_mode</c>.
/// </summary>
public enum EQueryAccessMode
{
    /// <summary>
    /// Unclassified legacy/default entry; fails safe to Primary.
    /// </summary>
    [Display(Name = "Unspecified")]
    Unspecified = 0,

    /// <summary>
    /// Pure read query tolerating asynchronous replication lag; eligible for Read Replica routing.
    /// </summary>
    [Display(Name = "Read")]
    Read = 1,

    /// <summary>
    /// Strong-consistency read (RYOW, Auth/RBAC self-heal, OCC, uniqueness); pinned to Primary.
    /// </summary>
    [Display(Name = "ReadPrimary")]
    ReadPrimary = 2,

    /// <summary>
    /// Data-mutating DML, DDL, writable CTE, or mutating stored procedure; pinned to Primary.
    /// </summary>
    [Display(Name = "Write")]
    Write = 3
}

/// <summary>
/// Extension conversions for <see cref="EQueryAccessMode"/>.
/// </summary>
public static class QueryAccessModeExtensions
{
    /// <summary>
    /// Maps a declarative <see cref="EQueryAccessMode"/> from <c>tblmaster</c> to runtime <see cref="EDbAccessMode"/>.
    /// Only <see cref="EQueryAccessMode.Read"/> routes to replicas; all other values fail safe to Primary (<see cref="EDbAccessMode.Write"/>).
    /// </summary>
    public static EDbAccessMode ToDbAccessMode(this EQueryAccessMode accessMode)
        => accessMode == EQueryAccessMode.Read ? EDbAccessMode.Read : EDbAccessMode.Write;
}
