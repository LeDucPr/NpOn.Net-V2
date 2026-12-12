using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;
using Microsoft.Extensions.Configuration;

namespace Common.Extensions.NpOn.CommonMode;

/// <summary>
/// Resolves and caches hierarchical configuration entries declared by <see cref="AppConfigAttribute"/> enums.
/// Canonical hierarchical paths (<c>Section:SubSection:Key</c>) take priority, with automatic fallback
/// to legacy flat enum field names and <see cref="LegacyConfigKeyAttribute"/> aliases while respecting
/// <see cref="IConfigurationRoot"/> provider precedence (e.g. environment variables overriding YAML files).
/// </summary>
public static class ApplicationConfigMode
{
    private static readonly ConcurrentDictionary<Enum, string> Configs = new();
    private static readonly ConcurrentDictionary<Enum, string[]> KeyLookupCache = new();

    extension(IConfiguration configuration)
    {
        public void InitConfigs(params Type[] enumTypes)
        {
            foreach (var type in enumTypes)
            {
                if (!type.IsEnum) continue;

                if (!type.IsDefined(typeof(AppConfigAttribute), false))
                    throw new InvalidOperationException($"{type.Name} need attribute [AppConfig] to init app config");

                InitInternal(configuration, type, overwrite: false);
            }
        }

        public void ReloadConfigs(params Type[] enumTypes)
        {
            foreach (var type in enumTypes)
            {
                if (!type.IsEnum) continue;

                if (!type.IsDefined(typeof(AppConfigAttribute), false))
                    throw new InvalidOperationException($"{type.Name} need attribute [AppConfig] to init app config");

                InitInternal(configuration, type, overwrite: true);
            }
        }

        /// <summary>
        /// Resolves a configuration value for <paramref name="key"/> using its canonical hierarchical key first,
        /// falling back to legacy keys while honoring provider precedence when <paramref name="configuration"/>
        /// is an <see cref="IConfigurationRoot"/>.
        /// </summary>
        public string? ResolveConfigValue(Enum key)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(key);

            string[] lookupKeys = GetLookupKeys(key);
            return ResolveFirstNonEmpty(configuration, lookupKeys);
        }

        /// <summary>
        /// Resolves the first non-whitespace value among <paramref name="candidateKeys"/> while respecting
        /// provider precedence (later providers such as EnvironmentVariables override earlier YAML/JSON providers).
        /// </summary>
        public string? ResolveFirstNonEmpty(params string[] candidateKeys)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            if (candidateKeys is null || candidateKeys.Length == 0)
            {
                return null;
            }

            if (configuration is IConfigurationRoot root)
            {
                // Traverse from highest-precedence provider (last) to lowest (first)
                // so a legacy flat environment variable still overrides a hierarchical YAML default.
                var providers = root.Providers as IList<IConfigurationProvider> ?? root.Providers.ToList();
                for (int i = providers.Count - 1; i >= 0; i--)
                {
                    IConfigurationProvider provider = providers[i];
                    foreach (string candidate in candidateKeys)
                    {
                        if (provider.TryGet(candidate, out string? value) && !string.IsNullOrWhiteSpace(value))
                        {
                            return value;
                        }
                    }
                }

                return null;
            }

            foreach (string candidate in candidateKeys)
            {
                string? value = configuration[candidate];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return null;
        }
    }

    private static void InitInternal(IConfiguration configuration, Type enumType, bool overwrite = false)
    {
        foreach (var field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var key = (Enum)field.GetValue(null)!;

            if (!overwrite && Configs.TryGetValue(key, out var existing) && !string.IsNullOrWhiteSpace(existing))
                continue;

            string[] lookupKeys = GetLookupKeys(key, field);
            string? value = configuration.ResolveFirstNonEmpty(lookupKeys);
            if (string.IsNullOrWhiteSpace(value))
            {
                if (overwrite)
                    Configs.TryRemove(key, out _);
                continue;
            }

            Configs[key] = value;
        }
    }

    /// <summary>
    /// Returns the canonical hierarchical configuration key declared by <see cref="DisplayAttribute"/>
    /// (or the enum member name when no display name is present).
    /// </summary>
    public static string GetCanonicalConfigKey(this Enum key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return GetLookupKeys(key)[0];
    }

    /// <summary>
    /// Returns the ordered list of configuration keys for <paramref name="key"/>:
    /// canonical hierarchical key first, followed by legacy flat name and any <see cref="LegacyConfigKeyAttribute"/> aliases.
    /// </summary>
    public static IReadOnlyList<string> GetConfigLookupKeys(this Enum key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return GetLookupKeys(key);
    }

    private static string[] GetLookupKeys(Enum key, FieldInfo? fieldInfo = null)
    {
        return KeyLookupCache.GetOrAdd(key, static (enumKey, providedField) =>
        {
            FieldInfo? field = providedField ?? enumKey.GetType().GetField(enumKey.ToString(), BindingFlags.Public | BindingFlags.Static);
            if (field is null)
            {
                return [enumKey.ToString()];
            }

            var keys = new List<string>(3);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string? canonical = field.GetCustomAttribute<DisplayAttribute>()?.GetName();
            if (!string.IsNullOrWhiteSpace(canonical) && seen.Add(canonical))
            {
                keys.Add(canonical);
            }

            if (seen.Add(field.Name))
            {
                keys.Add(field.Name);
            }

            foreach (var legacy in field.GetCustomAttributes<LegacyConfigKeyAttribute>())
            {
                if (!string.IsNullOrWhiteSpace(legacy.Key) && seen.Add(legacy.Key))
                {
                    keys.Add(legacy.Key);
                }
            }

            return keys.ToArray();
        }, fieldInfo);
    }

    public static string? GetAppSettingConfig(this EApplicationConfiguration e) => GetInternal(e);
    public static string? GetAppSettingConfig(this EUrlConfiguration e) => GetInternal(e);
    public static string? GetAppSettingConfig(this Enum e) => GetInternal(e);

    private static string? GetInternal(Enum e)
    {
        Configs.TryGetValue(e, out var value);
        return value;
    }
}
