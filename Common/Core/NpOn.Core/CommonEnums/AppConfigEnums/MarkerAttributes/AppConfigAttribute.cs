namespace Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;

/// <summary>
/// Marks an enum whose fields map to hierarchical configuration keys resolved by <c>ApplicationConfigMode</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Enum)]
public class AppConfigAttribute : Attribute
{
}

/// <summary>
/// Declares an additional backward-compatible configuration key (flat or previous hierarchy)
/// checked as a fallback when the canonical <see cref="System.ComponentModel.DataAnnotations.DisplayAttribute"/> path is absent.
/// </summary>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
public sealed class LegacyConfigKeyAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}
