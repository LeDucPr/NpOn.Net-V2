using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;

namespace Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;

/// <summary>
/// Manages cached two-way ZeroMQ client providers keyed by target service URL configuration.
/// </summary>
public class ZeroMqTwoWayFactory : IZeroMqTwoWayFactory
{
    private readonly BaseZeroMqTwoWayHandler[] _handlers;
    private readonly IWrapperCacheStore<EUrlConfiguration, IZeroMqTwoWayProvider> _cacheStore =
        new WrapperCacheStore<EUrlConfiguration, IZeroMqTwoWayProvider>();

    public ZeroMqTwoWayFactory(IEnumerable<BaseZeroMqTwoWayHandler>? handlers = null)
    {
        _handlers = handlers?.ToArray() ?? [];
    }

    public IZeroMqTwoWayProvider? TryGet(EUrlConfiguration urlConfiguration)
    {
        return _cacheStore.TryGetValue(urlConfiguration, out var value) ? value : null;
    }

    public async Task<bool> TrySendTo<TRequest>(IEnumerable<EUrlConfiguration>? configurations, TRequest request)
    {
        var configurationList = configurations?.ToList();
        if (configurationList is not { Count: > 0 })
            return true;

        var sendTasks = configurationList.Select(async configuration =>
        {
            try
            {
                IZeroMqTwoWayProvider provider = await CreateClientAsync(configuration).ConfigureAwait(false);
                var result = await provider.SendAsync(request).ConfigureAwait(false);
                return result?.Status ?? false;
            }
            catch (Exception)
            {
                return false;
            }
        });

        bool[] results = await Task.WhenAll(sendTasks).ConfigureAwait(false);
        return results.All(status => status);
    }

    public async Task<IZeroMqTwoWayProvider> CreateClientAsync(EUrlConfiguration urlConfig)
    {
        // Guard against cache stampede when concurrent callers resolve the same target URL.
        return await _cacheStore.GetOrAddAsync(urlConfig, async config =>
        {
            string rawUrl = config.GetAppSettingConfig().AsEmptyString();
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri))
                throw new ArgumentException($"Invalid URL configuration for '{config}'.", nameof(urlConfig));

            string ipcConnectionString = ZeroMqIpcHelper.CombineConnectionStringIpc(uri.Port);

            var connectOption = new ZeroMqConnectOption();
            connectOption.SetConnectionString(ipcConnectionString);

            var factoryWrapper = new ZeroMqTwoWayProvider(connectOption);

            foreach (var handler in _handlers)
            {
                factoryWrapper += handler;
            }

            var (success, errorString) = await factoryWrapper.BuildFactoryAsync().ConfigureAwait(false);
            if (!success)
            {
                throw new InvalidOperationException($"Failed to build ZeroMQ TwoWay factory: {errorString}");
            }

            return factoryWrapper;
        }).ConfigureAwait(false);
    }
}
