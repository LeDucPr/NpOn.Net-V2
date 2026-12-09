using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;
using Microsoft.Extensions.Configuration;

namespace Common.Extensions.NpOn.CommonMode;

public static class ApplicationConfigMode
{
    private static readonly ConcurrentDictionary<Enum, string> Configs = new();

    extension(IConfiguration configuration)
    {
        // public void InitAllConfigs()
        // {
        //     var enumTypes = AppDomain.CurrentDomain.GetAssemblies()
        //         .SelectMany(a => a.GetTypes())
        //         .Where(t => t.IsEnum && t.IsDefined(typeof(AppConfigAttribute), false));
        //
        //     foreach (var enumType in enumTypes)
        //     {
        //         InitInternal(configuration, enumType);
        //     }
        // }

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
    }

    private static void InitInternal(IConfiguration configuration, Type enumType, bool overwrite = false)
    {
        foreach (var field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var key = (Enum)field.GetValue(null)!;

            if (!overwrite && Configs.TryGetValue(key, out var existing) && !string.IsNullOrWhiteSpace(existing)) continue;
            var displayAttr = field.GetCustomAttribute<DisplayAttribute>();
            string keyConfig = displayAttr?.GetName() ?? field.Name;
            var value = configuration[keyConfig]; // "Parent:Child:Constant"
            if (string.IsNullOrWhiteSpace(value))
            {
                if (overwrite)
                    Configs.TryRemove(key, out _);
                continue;
            }

            Configs[key] = value;
        }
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