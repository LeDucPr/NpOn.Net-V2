using Microsoft.Extensions.DependencyInjection;

namespace Common.Extensions.NpOn.Messaging;

/// <summary>
/// Default <see cref="INpOnMessagingBuilder"/> implementation backed by <see cref="IServiceCollection"/>.
/// </summary>
internal sealed class NpOnMessagingBuilder : INpOnMessagingBuilder
{
    /// <summary>
    /// Initializes a new instance of <see cref="NpOnMessagingBuilder"/>.
    /// </summary>
    public NpOnMessagingBuilder(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <inheritdoc />
    public IServiceCollection Services { get; }
}
