using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.BaseDbFactory.ReadReplicas;

/// <summary>
/// Dependency-injection helper that decorates an existing Primary <see cref="IBulkCapableFactoryWrapper"/>
/// registration with an opt-in Read-Replica wrapper without calling <c>BuildServiceProvider()</c>
/// and without modifying existing primary registration code.
/// </summary>
public static class ReadReplicaDiRegistrationHelper
{
    /// <summary>
    /// Decorates an already-registered singleton <typeparamref name="TService"/> with a read-replica wrapper
    /// and exposes the same instance under <typeparamref name="TReadService"/>.
    /// Returns <paramref name="services"/> unchanged when <typeparamref name="TService"/> is not registered
    /// or no valid replica endpoints are configured.
    /// </summary>
    public static IServiceCollection DecorateWithReadReplicas<TService, TReadService, TDecorator>(
        IServiceCollection services,
        EDb dbType,
        DbReadReplicaOptions options,
        Func<IServiceProvider, ReplicaEndpointOption, int, IDbDriverFactory> replicaFactoryBuilder,
        Func<TService, ReadReplicaExecutor, TDecorator> decoratorBuilder)
        where TService : class, IBulkCapableFactoryWrapper
        where TReadService : class, IDbReadFactoryWrapper
        where TDecorator : class, TService, TReadService
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(replicaFactoryBuilder);
        ArgumentNullException.ThrowIfNull(decoratorBuilder);

        List<ReplicaEndpointOption> validReplicas = FilterValidReplicas(options);

        int existingIndex = -1;
        for (int i = services.Count - 1; i >= 0; i--)
        {
            if (services[i].ServiceType == typeof(TService))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex < 0)
            return services;

        // When 0 replicas are configured, keep TService completely untouched (zero overhead)
        // while still registering TReadService as a Primary pass-through so ValidateOnBuild succeeds.
        if (validReplicas.Count == 0)
        {
            services.AddSingleton<TReadService>(sp =>
            {
                TService primary = sp.GetRequiredService<TService>();
                var emptyRouter = new ReplicaPoolRouter([], options.LoadBalancePolicy, fallbackToPrimaryOnFailure: true);
                var logger = sp.GetService<ILogger<ReadReplicaExecutor>>();
                var executor = new ReadReplicaExecutor(dbType, emptyRouter, primary, logger);
                return decoratorBuilder(primary, executor);
            });
            return services;
        }

        ServiceDescriptor originalDescriptor = services[existingIndex];
        services.RemoveAt(existingIndex);

        services.AddSingleton<TService>(sp =>
        {
            TService primary = ResolveFromDescriptor<TService>(sp, originalDescriptor);
            var replicaEntries = new List<(IDbDriverFactory Factory, string Name, int Weight)>(validReplicas.Count);

            for (int i = 0; i < validReplicas.Count; i++)
            {
                ReplicaEndpointOption endpoint = validReplicas[i];
                int connNum = endpoint.ConnectionNumber is > 0
                    ? endpoint.ConnectionNumber.Value
                    : (options.DefaultReplicaConnectionNumber > 0
                        ? options.DefaultReplicaConnectionNumber
                        : DbReadReplicaOptions.DefaultConnectionCount);

                IDbDriverFactory replicaFactory = replicaFactoryBuilder(sp, endpoint, connNum);
                string slotName = string.IsNullOrWhiteSpace(endpoint.Name)
                    ? $"{dbType}-replica-{i}"
                    : endpoint.Name;

                replicaEntries.Add((replicaFactory, slotName, endpoint.Weight));
            }

            var router = new ReplicaPoolRouter(
                replicaEntries,
                options.LoadBalancePolicy,
                options.FallbackToPrimaryOnFailure,
                options.FailureThresholdBeforeCircuitOpen,
                options.UnhealthyCooldownSeconds);

            var logger = sp.GetService<ILogger<ReadReplicaExecutor>>();
            var executor = new ReadReplicaExecutor(dbType, router, primary, logger);
            return decoratorBuilder(primary, executor);
        });

        services.AddSingleton<TReadService>(sp => (TReadService)(object)sp.GetRequiredService<TService>());
        return services;
    }

    /// <summary>
    /// Parses delimited replica connection strings (separated by <c>||</c> or newlines) into <see cref="DbReadReplicaOptions"/>
    /// when no programmatic endpoints were added yet.
    /// </summary>
    public static void TryPopulateFromDelimitedConfig(DbReadReplicaOptions options, string? delimitedConnectionStrings)
    {
        if (options.Replicas.Count > 0 || string.IsNullOrWhiteSpace(delimitedConnectionStrings))
            return;

        string[] parts = delimitedConnectionStrings.Split(
            ["||", "\r\n", "\n"],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (int i = 0; i < parts.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(parts[i]))
            {
                options.AddReplica(parts[i]);
            }
        }
    }

    private static List<ReplicaEndpointOption> FilterValidReplicas(DbReadReplicaOptions options)
    {
        var valid = new List<ReplicaEndpointOption>(options.Replicas.Count);
        for (int i = 0; i < options.Replicas.Count; i++)
        {
            ReplicaEndpointOption endpoint = options.Replicas[i];
            if (!string.IsNullOrWhiteSpace(endpoint.ConnectionString))
                valid.Add(endpoint);
        }

        return valid;
    }

    private static TService ResolveFromDescriptor<TService>(IServiceProvider sp, ServiceDescriptor descriptor)
        where TService : class
    {
        if (descriptor.ImplementationInstance is TService instance)
            return instance;

        if (descriptor.ImplementationFactory != null)
            return (TService)descriptor.ImplementationFactory(sp);

        if (descriptor.ImplementationType != null)
            return (TService)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType);

        throw new InvalidOperationException(
            $"Unable to construct primary service '{typeof(TService).Name}' from its original ServiceDescriptor.");
    }
}
