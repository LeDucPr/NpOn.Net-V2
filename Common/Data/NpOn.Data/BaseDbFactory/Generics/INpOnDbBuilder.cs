using Microsoft.Extensions.DependencyInjection;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Fluent builder for configuring UDAL data access services and database provider registrations.
/// </summary>
public interface INpOnDbBuilder
{
    /// <summary>
    /// Gets the underlying dependency injection service collection.
    /// </summary>
    IServiceCollection Services { get; }
}
