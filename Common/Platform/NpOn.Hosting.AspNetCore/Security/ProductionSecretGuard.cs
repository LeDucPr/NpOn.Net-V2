using System.Collections.Frozen;
using System.Text;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Common.Applications.NpOn.CommonApplication;

/// <summary>
/// Validates that sample development secrets, weak signing keys, and default database/broker passwords
/// are not active when <see cref="EApplicationConfiguration.IsDevEnvironment"/> resolves to <see langword="false"/>.
/// </summary>
public static class ProductionSecretGuard
{
    /// <summary>
    /// Minimum required character length for HMAC/JWT signing secrets outside development.
    /// </summary>
    public const int MinimumProductionSecretLength = 32;

    /// <summary>
    /// Sample JWT signing key distributed in development <c>appsettings.yaml</c> files.
    /// </summary>
    public const string SampleDevJwtSigningKey =
        "h987HG&H&G$T*h*8Yo8Y!&iy8ttg*I$%U_YhKJ$#uG8Q7T_G^87!G@H9QN87*tyh&H$uM!iy$G7_68Rf&$*hY97^8Hu_iYG8!67GFtfG87TG*&^tKioGTK";

    /// <summary>
    /// Sample inter-service HMAC secret distributed in development <c>appsettings.yaml</c> files.
    /// </summary>
    public const string SampleInterServiceSecretKey =
        InterServiceTokenService.DefaultDevPlaceholderSecret;

    /// <summary>
    /// Sample inter-service mTLS certificate password distributed in development <c>appsettings.yaml</c> files.
    /// </summary>
    public const string SampleCertPassword = "NpOn_V2_Cert_Password";

    /// <summary>
    /// Sample Kafka SASL password distributed in development <c>appsettings.yaml</c> files.
    /// </summary>
    public const string SampleKafkaSaslPassword = "npon_admin_pass";

    private const string SampleRedisPassword = "NpOn.Net-V2_Dragonfly";
    private const string SampleKafkaSaslUsername = "npon_admin";

    private static readonly FrozenSet<string> SampleSqlPasswords =
        new[] { "password", "yugabyte", "root", "123456" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SampleRedisPasswords =
        new[] { SampleRedisPassword, "password", "123456" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SampleUriPasswords =
        new[] { "password", "admin", "minioadmin", "123456" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] ConnectionListDelimiters = ["||", "\r\n", "\n"];

    /// <summary>
    /// Resolves whether the host should run in development mode by checking
    /// <see cref="EApplicationConfiguration.IsDevEnvironment"/> first and falling back to
    /// <paramref name="hostEnvironment"/> when the configuration key is omitted or non-boolean.
    /// </summary>
    /// <param name="configuration">Configuration root or section to inspect.</param>
    /// <param name="hostEnvironment">Optional ASP.NET Core host environment fallback.</param>
    /// <returns><see langword="true"/> when development mode is active; otherwise <see langword="false"/>.</returns>
    public static bool ResolveIsDevEnvironment(
        IConfiguration configuration,
        IHostEnvironment? hostEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? configured = configuration.ResolveConfigValue(EApplicationConfiguration.IsDevEnvironment);
        if (!string.IsNullOrWhiteSpace(configured) &&
            bool.TryParse(configured.Trim(), out bool isDevEnvironment))
        {
            return isDevEnvironment;
        }

        return hostEnvironment?.IsDevelopment() ?? false;
    }

    /// <summary>
    /// Validates active secrets and credentials in <paramref name="configuration"/> when running outside
    /// development mode and returns a read-only list of key-scoped violation descriptions without exposing raw secrets.
    /// </summary>
    /// <param name="configuration">Configuration root or section to validate.</param>
    /// <param name="hostEnvironment">Optional ASP.NET Core host environment fallback.</param>
    /// <param name="requireJwtSigningKey">
    /// <see langword="true"/> for hosts that issue or validate user JWTs (HTTP edge gateways or AccountService).
    /// </param>
    /// <returns>A read-only list of configuration key violation messages; empty when valid or in dev mode.</returns>
    public static IReadOnlyList<string> Validate(
        IConfiguration configuration,
        IHostEnvironment? hostEnvironment = null,
        bool requireJwtSigningKey = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (ResolveIsDevEnvironment(configuration, hostEnvironment))
        {
            return [];
        }

        var violations = new List<string>();
        EInterServiceAuthMode authMode = ResolveAuthMode(configuration);

        ValidateInterServiceJwtSecret(configuration, authMode, violations);
        ValidateUserJwtSigningKey(configuration, requireJwtSigningKey, violations);
        ValidateMtlsCertificatePasswords(configuration, authMode, violations);
        ValidateDatabaseCredentials(configuration, violations);
        ValidateMessagingCredentials(configuration, violations);

        return violations;
    }

    /// <summary>
    /// Validates active secrets and throws <see cref="InvalidOperationException"/> if any production secret
    /// rule is violated while <see cref="ResolveIsDevEnvironment"/> evaluates to <see langword="false"/>.
    /// </summary>
    /// <param name="configuration">Configuration root or section to validate.</param>
    /// <param name="hostEnvironment">Optional ASP.NET Core host environment fallback.</param>
    /// <param name="requireJwtSigningKey">
    /// <see langword="true"/> for hosts that issue or validate user JWTs (HTTP edge gateways or AccountService).
    /// </param>
    public static void ValidateOrThrow(
        IConfiguration configuration,
        IHostEnvironment? hostEnvironment = null,
        bool requireJwtSigningKey = false)
    {
        IReadOnlyList<string> violations = Validate(configuration, hostEnvironment, requireJwtSigningKey);
        if (violations.Count == 0)
        {
            return;
        }

        string details = string.Join("; ", violations);
        throw new InvalidOperationException(
            $"Production secret guard rejected startup because App:IsDevEnvironment is false and insecure or sample development credentials are configured. Violated keys: {details}");
    }

    private static EInterServiceAuthMode ResolveAuthMode(IConfiguration configuration)
    {
        string? configured = configuration.ResolveConfigValue(EApplicationConfiguration.InterServiceAuthMode);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string trimmed = configured.Trim();
            EInterServiceAuthMode? parsed = trimmed.ToEnum<EInterServiceAuthMode>()
                                            ?? trimmed.IntAsStringToEnum<EInterServiceAuthMode>();
            if (parsed.HasValue)
            {
                return parsed.Value;
            }
        }

        bool useMtlsFallback = configuration
            .ResolveConfigValue(EApplicationConfiguration.InterServiceUseMTLS)
            .AsDefaultBool();
        return useMtlsFallback ? EInterServiceAuthMode.Mtls : EInterServiceAuthMode.Jwt;
    }

    private static void ValidateInterServiceJwtSecret(
        IConfiguration configuration,
        EInterServiceAuthMode authMode,
        List<string> violations)
    {
        string keyName = EApplicationConfiguration.InterServiceSecretKey.GetCanonicalConfigKey();
        string? secret = configuration.ResolveConfigValue(EApplicationConfiguration.InterServiceSecretKey);

        if (string.IsNullOrWhiteSpace(secret))
        {
            violations.Add($"{keyName} (missing or empty)");
            return;
        }

        string trimmed = secret.Trim();
        if (string.Equals(trimmed, SampleInterServiceSecretKey, StringComparison.Ordinal))
        {
            violations.Add($"{keyName} (sample development secret must be replaced)");
            return;
        }

        if (authMode == EInterServiceAuthMode.Jwt && trimmed.Length < MinimumProductionSecretLength)
        {
            violations.Add($"{keyName} (must be at least {MinimumProductionSecretLength} characters for Jwt auth mode)");
        }
    }

    private static void ValidateUserJwtSigningKey(
        IConfiguration configuration,
        bool requireJwtSigningKey,
        List<string> violations)
    {
        string keyName = EApplicationConfiguration.JwtTokensKey.GetCanonicalConfigKey();
        string? signingKey = configuration.ResolveConfigValue(EApplicationConfiguration.JwtTokensKey);

        if (string.IsNullOrWhiteSpace(signingKey))
        {
            if (requireJwtSigningKey)
            {
                violations.Add($"{keyName} (missing or empty)");
            }

            return;
        }

        string trimmed = signingKey.Trim();
        if (string.Equals(trimmed, SampleDevJwtSigningKey, StringComparison.Ordinal))
        {
            violations.Add($"{keyName} (sample development JWT signing key must be replaced)");
            return;
        }

        if (requireJwtSigningKey && trimmed.Length < MinimumProductionSecretLength)
        {
            violations.Add($"{keyName} (must be at least {MinimumProductionSecretLength} characters)");
        }
    }

    private static void ValidateMtlsCertificatePasswords(
        IConfiguration configuration,
        EInterServiceAuthMode authMode,
        List<string> violations)
    {
        if (authMode != EInterServiceAuthMode.Mtls)
        {
            return;
        }

        ValidateCertificatePasswordKey(configuration, EApplicationConfiguration.InterServiceClientCertPassword, violations);
        ValidateCertificatePasswordKey(configuration, EApplicationConfiguration.InterServiceServerCertPassword, violations);
    }

    private static void ValidateCertificatePasswordKey(
        IConfiguration configuration,
        EApplicationConfiguration key,
        List<string> violations)
    {
        string keyName = key.GetCanonicalConfigKey();
        string? value = configuration.ResolveConfigValue(key);

        if (string.IsNullOrWhiteSpace(value))
        {
            violations.Add($"{keyName} (missing or empty for Mtls auth mode)");
            return;
        }

        if (string.Equals(value.Trim(), SampleCertPassword, StringComparison.Ordinal))
        {
            violations.Add($"{keyName} (sample development certificate password must be replaced)");
        }
    }

    private static void ValidateDatabaseCredentials(IConfiguration configuration, List<string> violations)
    {
        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUsePostgres))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.PostgresConnectionString, violations);
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.PostgresReadReplicaConnectionStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseClickhouse))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.ClickhouseConnectionString, violations);
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.ClickhouseReadReplicaConnectionStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseMssql))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.MssqlConnectionString, violations);
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.MssqlReadReplicaConnectionStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseMySql))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.MySqlConnectionString, violations);
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.MySqlReadReplicaConnectionStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseYugaBytePg))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.YugaBytePgConnectStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseCassandra))
        {
            ValidateSemicolonOrUriConnection(configuration, EApplicationConfiguration.CassandraConnectionString, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseRedisCache))
        {
            ValidateRedisConnection(configuration, EApplicationConfiguration.RedisConnectString, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseMongoDb))
        {
            ValidateUriOrKeyValueConnection(configuration, EApplicationConfiguration.MongoDbConnectionString, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseNeo4j))
        {
            ValidateUriOrKeyValueConnection(configuration, EApplicationConfiguration.Neo4jConnectionString, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseElasticSearch))
        {
            ValidateUriOrKeyValueConnection(configuration, EApplicationConfiguration.ElasticSearchConnectStrings, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseMinIo))
        {
            ValidateMinIoCredentials(configuration, violations);
        }
    }

    private static void ValidateMessagingCredentials(IConfiguration configuration, List<string> violations)
    {
        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseRabbitMq))
        {
            ValidateRabbitMqConnection(configuration, violations);
        }

        if (IsSectionEnabled(configuration, EApplicationConfiguration.IsUseKafka))
        {
            ValidateKafkaCredentials(configuration, violations);
        }
    }

    private static bool IsSectionEnabled(IConfiguration configuration, EApplicationConfiguration enabledKey)
    {
        return configuration.ResolveConfigValue(enabledKey).AsDefaultBool();
    }

    private static void ValidateSemicolonOrUriConnection(
        IConfiguration configuration,
        EApplicationConfiguration key,
        List<string> violations)
    {
        string? rawValue = configuration.ResolveConfigValue(key);
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        string keyName = key.GetCanonicalConfigKey();
        string[] segments = rawValue.Split(
            ConnectionListDelimiters,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string segment in segments)
        {
            if (TryExtractUriUserInfo(segment, out _, out string? uriPassword) &&
                uriPassword != null &&
                SampleSqlPasswords.Contains(uriPassword))
            {
                violations.Add($"{keyName} (sample development password must be replaced)");
                return;
            }

            if (TryExtractDelimitedKeyValuePassword(segment, ';', ["password", "pwd"], out string? kvPassword) &&
                kvPassword != null &&
                SampleSqlPasswords.Contains(kvPassword))
            {
                violations.Add($"{keyName} (sample development password must be replaced)");
                return;
            }
        }
    }

    private static void ValidateRedisConnection(
        IConfiguration configuration,
        EApplicationConfiguration key,
        List<string> violations)
    {
        string? rawValue = configuration.ResolveConfigValue(key);
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        string keyName = key.GetCanonicalConfigKey();
        string trimmed = rawValue.Trim();

        if (TryExtractUriUserInfo(trimmed, out _, out string? uriPassword) &&
            uriPassword != null &&
            SampleRedisPasswords.Contains(uriPassword))
        {
            violations.Add($"{keyName} (sample development password must be replaced)");
            return;
        }

        if (TryExtractDelimitedKeyValuePassword(trimmed, ',', ["password"], out string? kvPassword) &&
            kvPassword != null &&
            SampleRedisPasswords.Contains(kvPassword))
        {
            violations.Add($"{keyName} (sample development password must be replaced)");
        }
    }

    private static void ValidateUriOrKeyValueConnection(
        IConfiguration configuration,
        EApplicationConfiguration key,
        List<string> violations)
    {
        string? rawValue = configuration.ResolveConfigValue(key);
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        string keyName = key.GetCanonicalConfigKey();
        string[] segments = rawValue.Split(
            ConnectionListDelimiters,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string segment in segments)
        {
            if (TryCheckUriSegmentList(segment, SampleUriPasswords))
            {
                violations.Add($"{keyName} (sample development password must be replaced)");
                return;
            }

            if (TryExtractDelimitedKeyValuePassword(segment, ';', ["password", "pwd", "secretkey"], out string? kvPassword) &&
                kvPassword != null &&
                SampleUriPasswords.Contains(kvPassword))
            {
                violations.Add($"{keyName} (sample development password must be replaced)");
                return;
            }
        }
    }

    private static void ValidateMinIoCredentials(IConfiguration configuration, List<string> violations)
    {
        ValidateUriOrKeyValueConnection(configuration, EApplicationConfiguration.MinIoConnectionString, violations);

        string accessKeyName = EApplicationConfiguration.MinIoAccessKey.GetCanonicalConfigKey();
        string? accessKey = configuration.ResolveConfigValue(EApplicationConfiguration.MinIoAccessKey);
        if (!string.IsNullOrWhiteSpace(accessKey) &&
            string.Equals(accessKey.Trim(), "minioadmin", StringComparison.Ordinal))
        {
            violations.Add($"{accessKeyName} (sample development access key must be replaced)");
        }

        string secretKeyName = EApplicationConfiguration.MinIoSecretKey.GetCanonicalConfigKey();
        string? secretKey = configuration.ResolveConfigValue(EApplicationConfiguration.MinIoSecretKey);
        if (!string.IsNullOrWhiteSpace(secretKey))
        {
            string trimmedSecret = secretKey.Trim();
            if (string.Equals(trimmedSecret, "minioadmin", StringComparison.Ordinal) ||
                string.Equals(trimmedSecret, "password", StringComparison.Ordinal))
            {
                violations.Add($"{secretKeyName} (sample development secret key must be replaced)");
            }
        }
    }

    private static void ValidateRabbitMqConnection(IConfiguration configuration, List<string> violations)
    {
        string keyName = EApplicationConfiguration.RabbitMqConnection.GetCanonicalConfigKey();
        string? rawValue = configuration.ResolveConfigValue(EApplicationConfiguration.RabbitMqConnection);
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        string trimmed = rawValue.Trim();
        if (!TryExtractUriUserInfo(trimmed, out string? username, out string? password) || password is null)
        {
            return;
        }

        bool isSamplePair =
            (string.Equals(username, "rabbitmq", StringComparison.Ordinal) &&
             string.Equals(password, "password", StringComparison.Ordinal)) ||
            (string.Equals(username, "guest", StringComparison.Ordinal) &&
             string.Equals(password, "guest", StringComparison.Ordinal)) ||
            string.Equals(password, "password", StringComparison.Ordinal);

        if (isSamplePair)
        {
            violations.Add($"{keyName} (sample development credentials must be replaced)");
        }
    }

    private static void ValidateKafkaCredentials(IConfiguration configuration, List<string> violations)
    {
        string usernameKeyName = EApplicationConfiguration.SaslUsername.GetCanonicalConfigKey();
        string passwordKeyName = EApplicationConfiguration.SaslPassword.GetCanonicalConfigKey();
        string? username = configuration.ResolveConfigValue(EApplicationConfiguration.SaslUsername);
        string? password = configuration.ResolveConfigValue(EApplicationConfiguration.SaslPassword);

        if (!string.IsNullOrWhiteSpace(password))
        {
            string trimmedPassword = password.Trim();
            if (string.Equals(trimmedPassword, SampleKafkaSaslPassword, StringComparison.Ordinal) ||
                string.Equals(trimmedPassword, "password", StringComparison.Ordinal))
            {
                violations.Add($"{passwordKeyName} (sample development SASL password must be replaced)");
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(username) &&
            string.Equals(username.Trim(), SampleKafkaSaslUsername, StringComparison.Ordinal))
        {
            violations.Add($"{passwordKeyName} (missing SASL password for {usernameKeyName})");
        }
    }

    private static bool TryCheckUriSegmentList(string segment, FrozenSet<string> disallowedPasswords)
    {
        // Support comma/semicolon-separated URI lists (e.g. ElasticSearch endpoints) as well as single URIs.
        if (segment.Contains("://", StringComparison.Ordinal))
        {
            string[] candidates = segment.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string candidate in candidates)
            {
                if (TryExtractUriUserInfo(candidate, out _, out string? password) &&
                    password != null &&
                    disallowedPasswords.Contains(password))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryExtractUriUserInfo(
        string value,
        out string? username,
        out string? password)
    {
        username = null;
        password = null;

        int schemeSeparator = value.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> afterScheme = value.AsSpan(schemeSeparator + 3);
        int authorityEnd = afterScheme.IndexOfAny('/', '?', '#');
        ReadOnlySpan<char> authority = authorityEnd >= 0 ? afterScheme[..authorityEnd] : afterScheme;

        int atIndex = authority.LastIndexOf('@');
        if (atIndex < 0)
        {
            return false;
        }

        ReadOnlySpan<char> userInfo = authority[..atIndex];
        int colonIndex = userInfo.IndexOf(':');
        if (colonIndex < 0)
        {
            username = Uri.UnescapeDataString(userInfo.ToString());
            return true;
        }

        username = Uri.UnescapeDataString(userInfo[..colonIndex].ToString());
        password = Uri.UnescapeDataString(userInfo[(colonIndex + 1)..].ToString());
        return true;
    }

    private static bool TryExtractDelimitedKeyValuePassword(
        string connectionString,
        char pairDelimiter,
        ReadOnlySpan<string> passwordKeys,
        out string? password)
    {
        password = null;
        bool found = false;
        int length = connectionString.Length;
        int i = 0;

        while (i < length)
        {
            // Skip leading delimiters and whitespace before key.
            while (i < length && (connectionString[i] == pairDelimiter || char.IsWhiteSpace(connectionString[i])))
            {
                i++;
            }

            if (i >= length)
            {
                break;
            }

            int keyStart = i;
            int equalsIndex = -1;
            while (i < length && connectionString[i] != pairDelimiter)
            {
                if (connectionString[i] == '=')
                {
                    equalsIndex = i;
                    break;
                }

                i++;
            }

            if (equalsIndex <= keyStart)
            {
                while (i < length && connectionString[i] != pairDelimiter)
                {
                    i++;
                }

                if (i < length && connectionString[i] == pairDelimiter)
                {
                    i++;
                }

                continue;
            }

            ReadOnlySpan<char> rawKey = connectionString.AsSpan(keyStart, equalsIndex - keyStart).Trim();
            i = equalsIndex + 1;

            // Quotes only open at the start of the value; mid-value quotes/apostrophes are literal.
            while (i < length && char.IsWhiteSpace(connectionString[i]) && connectionString[i] != pairDelimiter)
            {
                i++;
            }

            string parsedValue;
            if (i < length && (connectionString[i] == '"' || connectionString[i] == '\''))
            {
                int valueStart = i;
                char quoteChar = connectionString[i];
                i++;
                bool closedQuote = false;
                var builder = new StringBuilder();
                while (i < length)
                {
                    char current = connectionString[i];
                    if (current == quoteChar)
                    {
                        if (i + 1 < length && connectionString[i + 1] == quoteChar)
                        {
                            builder.Append(quoteChar);
                            i += 2;
                            continue;
                        }

                        closedQuote = true;
                        i++;
                        break;
                    }

                    builder.Append(current);
                    i++;
                }

                if (closedQuote)
                {
                    while (i < length && connectionString[i] != pairDelimiter)
                    {
                        i++;
                    }

                    parsedValue = builder.ToString();
                }
                else
                {
                    i = valueStart;
                    while (i < length && connectionString[i] != pairDelimiter)
                    {
                        i++;
                    }

                    parsedValue = connectionString.AsSpan(valueStart, i - valueStart).Trim().ToString();
                }
            }
            else
            {
                int valueStart = i;
                while (i < length && connectionString[i] != pairDelimiter)
                {
                    i++;
                }

                parsedValue = connectionString.AsSpan(valueStart, i - valueStart).Trim().ToString();
            }

            if (i < length && connectionString[i] == pairDelimiter)
            {
                i++;
            }

            // Last-wins semantics matching DbConnectionStringBuilder / ADO.NET.
            if (MatchesAnyKey(rawKey, passwordKeys))
            {
                password = parsedValue;
                found = true;
            }
        }

        return found;
    }

    private static bool MatchesAnyKey(ReadOnlySpan<char> key, ReadOnlySpan<string> candidates)
    {
        foreach (string candidate in candidates)
        {
            if (key.Equals(candidate.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
