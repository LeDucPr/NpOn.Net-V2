using Microsoft.Extensions.DependencyInjection;

namespace Common.Extensions.NpOn.Messaging;

/// <summary>
/// Fluent builder for configuring NpOn messaging and IoT broker providers.
/// </summary>
public interface INpOnMessagingBuilder
{
    /// <summary>
    /// Gets the underlying dependency injection service collection.
    /// </summary>
    IServiceCollection Services { get; }
}
