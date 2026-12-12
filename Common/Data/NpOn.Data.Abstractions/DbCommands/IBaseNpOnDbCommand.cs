using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace Common.Extensions.NpOn.ICommonDb.DbCommands;

public interface IBaseNpOnDbCommand
{
    // for output
    bool IsValidCommandText { get; }
    EDb DataBaseType { get; }
    EDbLanguage? DatabaseLanguage { get; }
    List<INpOnDbCommandParam>? Parameters { get; }
    bool IsFetchKeyInfo { get; }

    /// <summary>
    /// Optional runtime access mode used by read-replica routers and cluster-aware drivers.
    /// Defaults to <see cref="EDbAccessMode.Unspecified"/> for full backward compatibility.
    /// </summary>
    EDbAccessMode AccessMode => EDbAccessMode.Unspecified;

    /// <summary>
    /// Indicates whether this command is a pure idempotent read safe for immediate zombie-socket retry,
    /// independent of whether it is pinned to Primary (e.g. <see cref="EQueryAccessMode.ReadPrimary"/>).
    /// </summary>
    bool IsIdempotentRead => AccessMode == EDbAccessMode.Read;
}