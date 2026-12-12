using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Extensions.NpOn.HeaderConfig;

/// <summary>
/// Resolves inter-service authentication mode, transport limits, proxy rules, and service identity aliases.
/// </summary>
public static class InterServiceAuthConfigHelper
{
    public const string DefaultServiceMeshTrustDomain = "cluster.local";
    public const int DefaultGrpcMaxMessageSizeBytes = 30 * 1024 * 1024;
    public const int DefaultGrpcTimeoutSeconds = 60;
    public const int DefaultGrpcMaxConnectionsPerServer = 128;
    public const int DefaultForwardedHeadersLimit = 1;
    public const int DefaultGrpcConnectTimeoutSeconds = 15;

    private static readonly string[] DefaultTrustedProxyIps = ["127.0.0.1", "::1"];

    private static readonly IReadOnlyDictionary<EInterServiceIdentity, string[]> IdentityAliases =
        new Dictionary<EInterServiceIdentity, string[]>
        {
            [EInterServiceIdentity.Sso] = ["SSO", "sso", "sso-controller"],
            [EInterServiceIdentity.AccountService] = ["AccountService", "accountservice", "account-service"],
            [EInterServiceIdentity.QueryService] = ["QueryService", "queryservice", "query-service"],
            [EInterServiceIdentity.QueryDeployCli] = ["QueryDeployCli", "querydeploycli"],
            [EInterServiceIdentity.TrackerService] = ["TrackerService", "trackerservice", "tracker-service"]
        };

    public static EInterServiceAuthMode ResolveAuthMode()
    {
        var useMtlsFallback = EApplicationConfiguration.InterServiceUseMTLS.GetAppSettingConfig().AsDefaultBool();
        return ResolveAuthMode(useMtlsFallback);
    }

    public static EInterServiceAuthMode ResolveAuthMode(bool useMtlsFallback)
    {
        var configured = EApplicationConfiguration.InterServiceAuthMode.GetAppSettingConfig();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var parsed = configured.Trim().ToEnum<EInterServiceAuthMode>()
                         ?? configured.Trim().IntAsStringToEnum<EInterServiceAuthMode>();
            if (parsed.HasValue)
                return parsed.Value;
        }

        return useMtlsFallback ? EInterServiceAuthMode.Mtls : EInterServiceAuthMode.Jwt;
    }

    public static IReadOnlyList<string> GetAllowedIdentities()
    {
        return ParseCsvList(EApplicationConfiguration.InterServiceAllowedIdentities.GetAppSettingConfig());
    }

    public static IReadOnlyList<string> GetAllowedIdentities(IEnumerable<EInterServiceIdentity>? defaultWhitelist)
    {
        var configured = ParseCsvList(EApplicationConfiguration.InterServiceAllowedIdentities.GetAppSettingConfig());
        if (configured.Count > 0)
        {
            var expanded = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in configured)
            {
                if (TryResolveEnumIdentity(entry, out var enumIdentity))
                {
                    foreach (var alias in ResolveIdentityAliases(enumIdentity))
                    {
                        if (seen.Add(alias))
                            expanded.Add(alias);
                    }
                }
                else if (seen.Add(entry))
                {
                    expanded.Add(entry);
                }
            }

            return expanded;
        }

        return defaultWhitelist != null ? ResolveIdentityAliases(defaultWhitelist) : [];
    }

    public static IReadOnlyList<string> ResolveIdentityAliases(EInterServiceIdentity identity)
    {
        return IdentityAliases.TryGetValue(identity, out var aliases) ? aliases : [];
    }

    public static IReadOnlyList<string> ResolveIdentityAliases(IEnumerable<EInterServiceIdentity>? identities)
    {
        if (identities == null)
            return [];

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var identity in identities)
        {
            foreach (var alias in ResolveIdentityAliases(identity))
            {
                if (seen.Add(alias))
                    result.Add(alias);
            }
        }

        return result;
    }

    public static int GetGrpcMaxMessageSizeBytes()
    {
        int configured = EApplicationConfiguration.GrpcMaxMessageSizeBytes.GetAppSettingConfig().AsDefaultInt();
        return configured > 0 ? configured : DefaultGrpcMaxMessageSizeBytes;
    }

    public static int GetGrpcTimeoutSeconds()
    {
        int configured = EApplicationConfiguration.GrpcTimeoutSeconds.GetAppSettingConfig().AsDefaultInt();
        return configured > 0 ? configured : DefaultGrpcTimeoutSeconds;
    }

    public static int GetGrpcMaxConnectionsPerServer()
    {
        int configured = EApplicationConfiguration.GrpcMaxConnectionsPerServer.GetAppSettingConfig().AsDefaultInt();
        return configured > 0 ? configured : DefaultGrpcMaxConnectionsPerServer;
    }

    public static IReadOnlyList<string> GetTrustedProxyIps()
    {
        var configured = ParseCsvList(EApplicationConfiguration.InterServiceTrustedProxyIps.GetAppSettingConfig());
        return configured.Count > 0 ? configured : DefaultTrustedProxyIps;
    }

    public static IReadOnlyList<string> GetTrustedForwardedProxies()
    {
        var configured = ParseCsvList(EApplicationConfiguration.TrustedForwardedProxies.GetAppSettingConfig());
        return configured.Count > 0 ? configured : GetTrustedProxyIps();
    }

    public static string GetServiceMeshTrustDomain()
    {
        var configured = EApplicationConfiguration.InterServiceServiceMeshTrustDomain.GetAppSettingConfig();
        return string.IsNullOrWhiteSpace(configured) ? DefaultServiceMeshTrustDomain : configured.Trim();
    }

    public static IReadOnlyList<string> GetServerSanHosts()
    {
        return ParseCsvList(EApplicationConfiguration.InterServiceServerSanHosts.GetAppSettingConfig());
    }

    public static IReadOnlyList<string> ParseCsvList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? [] : parts;
    }

    private static bool TryResolveEnumIdentity(string value, out EInterServiceIdentity identity)
    {
        var trimmed = value.Trim();
        if (Enum.TryParse(trimmed, ignoreCase: true, out identity) && Enum.IsDefined(identity))
            return true;

        foreach (var pair in IdentityAliases)
        {
            foreach (var alias in pair.Value)
            {
                if (alias.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    identity = pair.Key;
                    return true;
                }
            }
        }

        identity = default;
        return false;
    }
}
