using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dependency injection registration extensions for core UDAL data-access infrastructure.
/// </summary>
public static class NpOnDataServiceCollectionExtensions
{
    /// <summary>
    /// Registers core UDAL data-access services (<see cref="IObjectPoolStore"/> and
    /// <see cref="INpOnDbFactoryRegistry"/>) and returns a fluent <see cref="INpOnDbBuilder"/>
    /// for registering individual database providers.
    /// </summary>
    public static INpOnDbBuilder AddNpOnData(
        this IServiceCollection services,
        Action<NpOnDataOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new NpOnDataOptions();
        configure?.Invoke(options);

        if (options.ObjectPoolStore != null)
        {
            services.TryAddSingleton(options.ObjectPoolStore);
        }
        else if (options.RegisterDefaultObjectPoolStore)
        {
            services.TryAddSingleton<IObjectPoolStore, ObjectPoolStore>();
        }

        services.TryAddSingleton<INpOnDbFactoryRegistry, NpOnDbFactoryRegistry>();
        return new NpOnDbBuilder(services);
    }
}
