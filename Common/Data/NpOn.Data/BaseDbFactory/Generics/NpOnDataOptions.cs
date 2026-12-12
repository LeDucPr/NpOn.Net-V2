using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Options for configuring core UDAL data-access services via <c>AddNpOnData</c>.
/// </summary>
public sealed class NpOnDataOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether to register the default <see cref="ObjectPoolStore"/>
    /// when no <see cref="IObjectPoolStore"/> instance is already registered. Defaults to <c>true</c>.
    /// </summary>
    public bool RegisterDefaultObjectPoolStore { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional pre-allocated <see cref="IObjectPoolStore"/> instance to register as a singleton.
    /// </summary>
    public IObjectPoolStore? ObjectPoolStore { get; set; }
}
