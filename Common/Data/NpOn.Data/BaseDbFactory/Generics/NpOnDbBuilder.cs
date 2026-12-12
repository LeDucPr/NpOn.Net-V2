using Microsoft.Extensions.DependencyInjection;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Default <see cref="INpOnDbBuilder"/> implementation backed by <see cref="IServiceCollection"/>.
/// </summary>
internal sealed class NpOnDbBuilder : INpOnDbBuilder
{
    /// <summary>
    /// Initializes a new instance of <see cref="NpOnDbBuilder"/>.
    /// </summary>
    public NpOnDbBuilder(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <inheritdoc />
    public IServiceCollection Services { get; }
}
