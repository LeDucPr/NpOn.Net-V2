namespace Common.Extensions.NpOn.HeaderConfig;

/// <summary>
/// Marker contract for transport header configuration providers.
/// </summary>
public interface IHeaderConfig;

/// <summary>
/// Typed transport header configuration supporting key replacement and baseline entry inspection.
/// </summary>
public interface IHeaderConfig<out TMetadata, TEntry> : IHeaderConfig
{
    void Replace(string key, string value);
    TMetadata? GetHeader();
    List<TEntry>? GetAllEntries();
}
