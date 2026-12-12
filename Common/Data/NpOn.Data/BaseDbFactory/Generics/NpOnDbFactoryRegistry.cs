using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;

namespace Common.Extensions.NpOn.BaseDbFactory.Generics;

/// <summary>
/// Default <see cref="INpOnDbFactoryRegistry"/> implementation built from registered
/// <see cref="INpOnDbProviderRegistration"/> instances.
/// </summary>
public sealed class NpOnDbFactoryRegistry : INpOnDbFactoryRegistry
{
    private readonly Dictionary<EDb, INpOnDbProviderRegistration> _registrationsByDb;
    private readonly IReadOnlyCollection<EDb> _registeredProviders;

    /// <summary>
    /// Initializes a new instance of <see cref="NpOnDbFactoryRegistry"/>.
    /// </summary>
    public NpOnDbFactoryRegistry(IEnumerable<INpOnDbProviderRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        var allDbTypes = Enum.GetValues<EDb>();
        _registrationsByDb = new Dictionary<EDb, INpOnDbProviderRegistration>();

        foreach (INpOnDbProviderRegistration registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);

            foreach (EDb candidate in allDbTypes)
            {
                if (candidate != EDb.Unknown && registration.Supports(candidate))
                {
                    _registrationsByDb[candidate] = registration;
                }
            }
        }

        _registeredProviders = _registrationsByDb.Keys.ToArray();
    }

    /// <inheritdoc />
    public bool IsRegistered(EDb dbType) =>
        dbType != EDb.Unknown && _registrationsByDb.ContainsKey(dbType);

    /// <inheritdoc />
    public IReadOnlyCollection<EDb> RegisteredProviders => _registeredProviders;

    /// <inheritdoc />
    public IDbDriverFactory CreateDriverFactory(EDb dbType, INpOnConnectOption option, int connectionNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(option);
        INpOnDbProviderRegistration registration = ResolveProvider(dbType);
        return registration.CreateDriverFactory(option, connectionNumber);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        EDb dbType,
        INpOnConnectOption option,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(option);
        INpOnDbProviderRegistration registration = ResolveProvider(dbType);
        return registration.CreateFactoryWrapper(dbType, option, connectionNumber, isUseCaching);
    }

    /// <inheritdoc />
    public IDbFactoryWrapper CreateFactoryWrapper(
        EDb dbType,
        string connectionString,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        INpOnDbProviderRegistration registration = ResolveProvider(dbType);
        return registration.CreateFactoryWrapper(dbType, connectionString, connectionNumber, isUseCaching);
    }

    private INpOnDbProviderRegistration ResolveProvider(EDb dbType)
    {
        if (dbType != EDb.Unknown && _registrationsByDb.TryGetValue(dbType, out INpOnDbProviderRegistration? registration))
        {
            return registration;
        }

        throw new NotSupportedException(
            $"Database provider '{dbType}' is not registered in {nameof(INpOnDbFactoryRegistry)}. " +
            $"Register the corresponding NpOn.Data.* provider package via builder.Services.AddNpOnData().Add<Provider>(...) before resolving it.");
    }
}
