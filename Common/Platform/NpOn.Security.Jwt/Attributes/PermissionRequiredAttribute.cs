namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Attributes;

/// <summary>
/// Documents a controller endpoint and optionally enforces a baseline permission mask.
/// A zero mask (<c>0</c>) indicates no additional baseline restriction beyond <see cref="PermissionControllerAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property)]
public sealed class PermissionRequiredAttribute : Attribute
{
    private readonly long _permissionMask;

    public string Description { get; }

    public PermissionRequiredAttribute(string? description = null)
    {
        Description = description ?? string.Empty;
        _permissionMask = 0;
    }

    public PermissionRequiredAttribute(string description, params long[] permissions)
    {
        Description = description ?? string.Empty;
        long combined = 0;
        if (permissions is { Length: > 0 })
        {
            foreach (long permission in permissions)
            {
                combined |= permission;
            }
        }

        _permissionMask = combined;
    }

    public PermissionRequiredAttribute(string description, params object[] permissions)
    {
        Description = description ?? string.Empty;
        _permissionMask = PermissionControllerAttribute.ExtractPermissionMask(permissions);
    }

    public bool IsHasPermission(long permissionMask)
    {
        if (_permissionMask == 0)
            return true;

        if (permissionMask == 0)
            return false;

        return (_permissionMask & permissionMask) != 0;
    }

    public bool IsHasPermission(Enum permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        return IsHasPermission(Convert.ToInt64(permission));
    }

    public long PermissionMask => _permissionMask;
    public long GetAllPermissionAsOne => _permissionMask;
}
