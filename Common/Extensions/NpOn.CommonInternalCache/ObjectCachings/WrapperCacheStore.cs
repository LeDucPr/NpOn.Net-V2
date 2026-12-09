using System.Collections.Concurrent;

namespace Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;

/// <summary>
/// A thread-safe, in-memory cache store that provides protection against cache stampede (thundering herd) issues
/// for both synchronous and asynchronous callers without sync-over-async blocking.
/// </summary>
public class WrapperCacheStore<TKey, TValue> : IWrapperCacheStore<TKey, TValue> where TKey : notnull
{
    private sealed class CacheEntry
    {
        public readonly WrapperCache<TValue>? DirectSyncWrapper;
        public readonly Lazy<WrapperCache<TValue>>? SyncLazy;
        public readonly Lazy<Task<WrapperCache<TValue>>>? AsyncLazy;

        public CacheEntry(WrapperCache<TValue> directSyncWrapper)
        {
            DirectSyncWrapper = directSyncWrapper;
        }

        public CacheEntry(Lazy<WrapperCache<TValue>> syncLazy)
        {
            SyncLazy = syncLazy;
        }

        public CacheEntry(Lazy<Task<WrapperCache<TValue>>> asyncLazy)
        {
            AsyncLazy = asyncLazy;
        }

        public bool TryGetReadyWrapper(out WrapperCache<TValue>? wrapper)
        {
            if (DirectSyncWrapper != null)
            {
                wrapper = DirectSyncWrapper;
                return true;
            }

            if (SyncLazy is { IsValueCreated: true })
            {
                try
                {
                    wrapper = SyncLazy.Value;
                    return true;
                }
                catch
                {
                    wrapper = null;
                    return false;
                }
            }

            if (AsyncLazy is { IsValueCreated: true } && AsyncLazy.Value.IsCompletedSuccessfully)
            {
                wrapper = AsyncLazy.Value.Result;
                return true;
            }

            wrapper = null;
            return false;
        }
    }

    private readonly ConcurrentDictionary<TKey, CacheEntry> _dict = new();

    public Dictionary<TKey, TValue> GetAll()
    {
        var result = new Dictionary<TKey, TValue>();
        foreach (var pair in _dict)
        {
            if (pair.Value.TryGetReadyWrapper(out var wrapper) && wrapper != null && !wrapper.IsExpired)
            {
                result[pair.Key] = wrapper.Value;
            }
        }

        return result;
    }

    public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory, TimeSpan? expiresIn = null)
    {
        ArgumentNullException.ThrowIfNull(factory);

        while (true)
        {
            if (_dict.TryGetValue(key, out var existingEntry))
            {
                if (existingEntry.DirectSyncWrapper != null)
                {
                    if (!existingEntry.DirectSyncWrapper.IsExpired)
                        return existingEntry.DirectSyncWrapper.Value;

                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                    continue;
                }

                if (existingEntry.SyncLazy != null)
                {
                    WrapperCache<TValue> wrapper;
                    try
                    {
                        wrapper = existingEntry.SyncLazy.Value;
                    }
                    catch
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        throw;
                    }

                    if (!wrapper.IsExpired)
                        return wrapper.Value;

                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                    continue;
                }

                if (existingEntry.AsyncLazy != null)
                {
                    if (existingEntry.AsyncLazy.IsValueCreated && existingEntry.AsyncLazy.Value.IsCompletedSuccessfully)
                    {
                        var wrapper = existingEntry.AsyncLazy.Value.Result;
                        if (!wrapper.IsExpired)
                            return wrapper.Value;

                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        continue;
                    }

                    if (existingEntry.AsyncLazy.IsValueCreated &&
                        (existingEntry.AsyncLazy.Value.IsFaulted || existingEntry.AsyncLazy.Value.IsCanceled))
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        continue;
                    }

                    // An async factory is still in-flight on this key; compute synchronously without blocking.
                    return factory(key);
                }
            }

            var newEntry = new CacheEntry(new Lazy<WrapperCache<TValue>>(
                () => new WrapperCache<TValue>(factory(key), expiresIn),
                LazyThreadSafetyMode.ExecutionAndPublication));

            var actualEntry = _dict.GetOrAdd(key, newEntry);
            if (actualEntry.DirectSyncWrapper != null)
            {
                if (!actualEntry.DirectSyncWrapper.IsExpired)
                    return actualEntry.DirectSyncWrapper.Value;

                _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, actualEntry));
                continue;
            }

            if (actualEntry.SyncLazy != null)
            {
                WrapperCache<TValue> finalWrapper;
                try
                {
                    finalWrapper = actualEntry.SyncLazy.Value;
                }
                catch
                {
                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, actualEntry));
                    throw;
                }

                if (!finalWrapper.IsExpired)
                    return finalWrapper.Value;

                _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, actualEntry));
                continue;
            }

            if (actualEntry.AsyncLazy != null &&
                actualEntry.AsyncLazy.IsValueCreated &&
                actualEntry.AsyncLazy.Value.IsCompletedSuccessfully &&
                !actualEntry.AsyncLazy.Value.Result.IsExpired)
            {
                return actualEntry.AsyncLazy.Value.Result.Value;
            }

            return factory(key);
        }
    }

    /// <summary>
    /// Asynchronously gets a value from the cache or adds it if it doesn't exist.
    /// This method is protected against cache stampede and evicts faulted factories.
    /// </summary>
    public async Task<TValue> GetOrAddAsync(
        TKey key,
        Func<TKey, Task<TValue>> factory,
        TimeSpan? expiresIn = null)
    {
        ArgumentNullException.ThrowIfNull(factory);

        while (true)
        {
            if (_dict.TryGetValue(key, out var existingEntry))
            {
                if (existingEntry.AsyncLazy != null)
                {
                    WrapperCache<TValue> wrapper;
                    try
                    {
                        wrapper = await existingEntry.AsyncLazy.Value.ConfigureAwait(false);
                    }
                    catch
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        throw;
                    }

                    if (!wrapper.IsExpired)
                        return wrapper.Value;

                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                    continue;
                }

                if (existingEntry.DirectSyncWrapper != null)
                {
                    if (!existingEntry.DirectSyncWrapper.IsExpired)
                        return existingEntry.DirectSyncWrapper.Value;

                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                    continue;
                }

                if (existingEntry.SyncLazy != null)
                {
                    WrapperCache<TValue> syncWrapper;
                    try
                    {
                        syncWrapper = existingEntry.SyncLazy.Value;
                    }
                    catch
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        throw;
                    }

                    if (!syncWrapper.IsExpired)
                        return syncWrapper.Value;

                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                    continue;
                }
            }

            var newEntry = new CacheEntry(new Lazy<Task<WrapperCache<TValue>>>(async () =>
            {
                var newValue = await factory(key).ConfigureAwait(false);
                return new WrapperCache<TValue>(newValue, expiresIn);
            }, LazyThreadSafetyMode.ExecutionAndPublication));

            var existingOrNewEntry = _dict.GetOrAdd(key, newEntry);
            if (existingOrNewEntry.AsyncLazy != null)
            {
                WrapperCache<TValue> finalWrapper;
                try
                {
                    finalWrapper = await existingOrNewEntry.AsyncLazy.Value.ConfigureAwait(false);
                }
                catch
                {
                    _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingOrNewEntry));
                    throw;
                }

                if (!finalWrapper.IsExpired)
                    return finalWrapper.Value;

                _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingOrNewEntry));
                continue;
            }

            if (existingOrNewEntry.TryGetReadyWrapper(out var ready) && ready != null && !ready.IsExpired)
            {
                return ready.Value;
            }
        }
    }

    public TValue AddOrUpdate(TKey key, TValue value, TimeSpan? expiresIn = null)
    {
        var entry = new CacheEntry(new WrapperCache<TValue>(value, expiresIn));
        _dict.AddOrUpdate(key, entry, (_, _) => entry);
        return value;
    }

    public TValue AddOrUpdate(
        TKey key,
        Func<TKey, TValue> addFactory,
        Func<TKey, TValue, TValue> updateFactory,
        TimeSpan? expiresIn = null)
    {
        ArgumentNullException.ThrowIfNull(addFactory);
        ArgumentNullException.ThrowIfNull(updateFactory);

        var resultEntry = _dict.AddOrUpdate(
            key,
            k => new CacheEntry(new WrapperCache<TValue>(addFactory(k), expiresIn)),
            (k, existingEntry) =>
            {
                if (existingEntry.TryGetReadyWrapper(out var ready) && ready != null && !ready.IsExpired)
                {
                    var updated = updateFactory(k, ready.Value);
                    return new CacheEntry(new WrapperCache<TValue>(updated, expiresIn));
                }

                if (existingEntry.SyncLazy is { IsValueCreated: false })
                {
                    try
                    {
                        var syncVal = existingEntry.SyncLazy.Value;
                        if (!syncVal.IsExpired)
                        {
                            var updated = updateFactory(k, syncVal.Value);
                            return new CacheEntry(new WrapperCache<TValue>(updated, expiresIn));
                        }
                    }
                    catch
                    {
                        // Fall through to addFactory on faulted prior entry
                    }
                }

                return new CacheEntry(new WrapperCache<TValue>(addFactory(k), expiresIn));
            });

        return resultEntry.DirectSyncWrapper!.Value;
    }

    public Task<TValue> AddOrUpdateAsync(TKey key, TValue value, TimeSpan? expiresIn = null)
    {
        return Task.FromResult(AddOrUpdate(key, value, expiresIn));
    }

    public async Task<TValue> AddOrUpdateAsync(
        TKey key,
        Func<TKey, Task<TValue>> addFactory,
        Func<TKey, TValue, Task<TValue>> updateFactory,
        TimeSpan? expiresIn = null)
    {
        ArgumentNullException.ThrowIfNull(addFactory);
        ArgumentNullException.ThrowIfNull(updateFactory);

        while (true)
        {
            if (_dict.TryGetValue(key, out var existingEntry))
            {
                WrapperCache<TValue>? existingWrapper = null;
                bool hasValidExisting = false;

                if (existingEntry.AsyncLazy != null)
                {
                    try
                    {
                        existingWrapper = await existingEntry.AsyncLazy.Value.ConfigureAwait(false);
                        hasValidExisting = !existingWrapper.IsExpired;
                    }
                    catch
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        continue;
                    }
                }
                else if (existingEntry.DirectSyncWrapper != null)
                {
                    existingWrapper = existingEntry.DirectSyncWrapper;
                    hasValidExisting = !existingWrapper.IsExpired;
                }
                else if (existingEntry.SyncLazy != null)
                {
                    try
                    {
                        existingWrapper = existingEntry.SyncLazy.Value;
                        hasValidExisting = !existingWrapper.IsExpired;
                    }
                    catch
                    {
                        _dict.TryRemove(new KeyValuePair<TKey, CacheEntry>(key, existingEntry));
                        continue;
                    }
                }

                TValue nextValue = hasValidExisting && existingWrapper != null
                    ? await updateFactory(key, existingWrapper.Value).ConfigureAwait(false)
                    : await addFactory(key).ConfigureAwait(false);

                var newEntry = new CacheEntry(new WrapperCache<TValue>(nextValue, expiresIn));
                if (_dict.TryUpdate(key, newEntry, existingEntry))
                    return nextValue;

                continue;
            }

            TValue addedValue = await addFactory(key).ConfigureAwait(false);
            var addedEntry = new CacheEntry(new WrapperCache<TValue>(addedValue, expiresIn));
            if (_dict.TryAdd(key, addedEntry))
                return addedValue;
        }
    }

    public bool TryGetValue(TKey key, out TValue? value)
    {
        value = default;
        if (_dict.TryGetValue(key, out var entry) &&
            entry.TryGetReadyWrapper(out var wrapper) &&
            wrapper != null &&
            !wrapper.IsExpired)
        {
            value = wrapper.Value;
            return true;
        }

        return false;
    }

    public bool Remove(TKey key) => _dict.TryRemove(key, out _);

    public bool TryRemove(TKey key, out TValue? value)
    {
        value = default;

        if (_dict.TryRemove(key, out var entry))
        {
            if (entry.TryGetReadyWrapper(out var wrapper) && wrapper != null && !wrapper.IsExpired)
            {
                value = wrapper.Value;
            }

            return true;
        }

        return false;
    }

    public void Clear() => _dict.Clear();

    public IEnumerable<TValue> Values
    {
        get
        {
            var validValues = new List<TValue>();
            foreach (var entry in _dict.Values)
            {
                if (entry.TryGetReadyWrapper(out var wrapper) && wrapper != null && !wrapper.IsExpired)
                {
                    validValues.Add(wrapper.Value);
                }
            }

            return validValues;
        }
    }

    public TValue? this[TKey key]
    {
        get
        {
            if (TryGetValue(key, out var value))
            {
                return value;
            }

            return default;
        }
        set
        {
            if (value != null)
            {
                AddOrUpdate(key, value);
            }
        }
    }
}