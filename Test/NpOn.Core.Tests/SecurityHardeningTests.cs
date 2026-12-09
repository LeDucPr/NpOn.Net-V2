using System.Net;
using System.Security.Cryptography;
using System.Text;
using Common.Applications.NpOn.CommonApplication;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace NpOn.Core.Tests;

[CollectionDefinition("SecurityHardeningEnv", DisableParallelization = true)]
public class SecurityHardeningEnvCollection;

[Collection("SecurityHardeningEnv")]
public class SecurityHardeningTests
{
    [Fact]
    public void PasswordSecurityMode_HashPassword_UsesPbkdf2Sha256_WithUniqueRandomSalt()
    {
        const string password = "NpOn@Healthcare!2026";
        string hash1 = PasswordSecurityMode.HashPassword(password, iterations: 50_000);
        string hash2 = PasswordSecurityMode.HashPassword(password, iterations: 50_000);

        Assert.StartsWith(PasswordSecurityMode.CurrentFormatPrefix, hash1, StringComparison.Ordinal);
        Assert.StartsWith(PasswordSecurityMode.CurrentFormatPrefix, hash2, StringComparison.Ordinal);
        Assert.NotEqual(hash1, hash2); // Unique 128-bit random salt per hash

        string[] parts = hash1.Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("v2", parts[0]);
        Assert.Equal("50000", parts[1]);
        Assert.Equal(PasswordSecurityMode.SaltSizeBytes, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(PasswordSecurityMode.SubkeySizeBytes, Convert.FromBase64String(parts[3]).Length);
        Assert.False(PasswordSecurityMode.NeedsRehash(hash1));
        Assert.Equal(string.Empty, PasswordSecurityMode.HashPassword("   "));
    }

    [Fact]
    public void PasswordSecurityMode_VerifyPassword_V2_SucceedsForValidAndRejectsInvalidOrMalformed()
    {
        const string password = "Strong#Password99";
        string storedHash = PasswordSecurityMode.HashPassword(password, iterations: 50_000);

        Assert.True(PasswordSecurityMode.VerifyPassword(password, storedHash));
        Assert.False(PasswordSecurityMode.VerifyPassword("Wrong#Password99", storedHash));
        Assert.False(PasswordSecurityMode.VerifyPassword("", storedHash));
        Assert.False(PasswordSecurityMode.VerifyPassword(password, ""));
        Assert.False(PasswordSecurityMode.VerifyPassword(password, "v2$100$invalid$hash")); // < 10_000 iterations
        Assert.False(PasswordSecurityMode.VerifyPassword(password, "v2$50000$not-base64!$not-base64!"));
        Assert.False(PasswordSecurityMode.VerifyPassword(password, "v2$onlythree$parts"));
    }

    [Fact]
    public void PasswordSecurityMode_VerifyPassword_LegacyMd5Pbkdf2Sha1_SucceedsViaFixedTimeEquals()
    {
        const string password = "LegacyUser123!";
        const string legacySalt = "NpOnLegacyStaticSalt";

        // Compute legacy MD5 + PBKDF2-SHA1 (369 iters, 20 bytes) hash
        string md5Hex = Convert.ToHexString(MD5.HashData(Encoding.ASCII.GetBytes(password))).ToLowerInvariant();
        byte[] legacySubkey = Rfc2898DeriveBytes.Pbkdf2(
            md5Hex,
            Encoding.UTF8.GetBytes(legacySalt),
            369,
            HashAlgorithmName.SHA1,
            20);
        string legacyStoredHash = Convert.ToBase64String(legacySubkey);

        Assert.True(PasswordSecurityMode.NeedsRehash(legacyStoredHash));
        // Plaintext verification against legacy hash
        Assert.True(PasswordSecurityMode.VerifyPassword(password, legacyStoredHash, legacySalt));
        // Pre-hashed legacy token verification
        Assert.True(PasswordSecurityMode.VerifyPassword(legacyStoredHash, legacyStoredHash, legacySalt));
        // Wrong password rejected
        Assert.False(PasswordSecurityMode.VerifyPassword("WrongLegacy123!", legacyStoredHash, legacySalt));
    }

    [Fact]
    public void PasswordSecurityMode_GenerateSecurePassword_EnforcesComplexityAndUsesCsprng()
    {
        Assert.Throws<ArgumentException>(() => PasswordSecurityMode.GenerateSecurePassword(7));

        var generated = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < 32; i++)
        {
            string pwd = PasswordSecurityMode.GenerateSecurePassword(20);
            Assert.Equal(20, pwd.Length);
            Assert.Contains(pwd, char.IsLower);
            Assert.Contains(pwd, char.IsUpper);
            Assert.Contains(pwd, char.IsDigit);
            Assert.Contains(pwd, c => !char.IsLetterOrDigit(c));
            generated.Add(pwd);
        }

        // CSPRNG should produce 32 unique 20-char passwords
        Assert.Equal(32, generated.Count);
    }

    [Theory]
    [InlineData("acc_srv_account", true)]
    [InlineData("_internal_table_01", true)]
    [InlineData("Users", true)]
    [InlineData("acc_srv_account; DROP TABLE users;--", false)]
    [InlineData("users' OR '1'='1", false)]
    [InlineData("123_starts_with_digit", false)]
    [InlineData("table name with spaces", false)]
    [InlineData("schema.table", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void SqlIdentifierValidator_ValidatesIdentifiersAndRejectsInjection(string? identifier, bool expectedValid)
    {
        Assert.Equal(expectedValid, SqlIdentifierValidator.IsValidIdentifier(identifier));

        if (expectedValid)
        {
            Assert.Equal(identifier, SqlIdentifierValidator.EnsureValidIdentifier(identifier));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => SqlIdentifierValidator.EnsureValidIdentifier(identifier));
        }
    }

    [Theory]
    [InlineData("public.acc_srv_account", true)]
    [InlineData("acc_srv_account", true)]
    [InlineData("a.b.c", false)]
    [InlineData("public.users; DROP TABLE x", false)]
    public void SqlIdentifierValidator_QualifiedIdentifier_WorksAsExpected(string identifier, bool expectedValid)
    {
        Assert.Equal(expectedValid, SqlIdentifierValidator.IsValidQualifiedIdentifier(identifier));
        if (!expectedValid)
        {
            Assert.Throws<ArgumentException>(() => SqlIdentifierValidator.EnsureValidQualifiedIdentifier(identifier));
        }
    }

    [Fact]
    public void InterServiceTokenService_ProductionGuard_RejectsMissingOrDefaultSecret_AndAcceptsStrongSecret()
    {
        string? originalEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production");

            Assert.Throws<InvalidOperationException>(() => new InterServiceTokenService(""));
            Assert.Throws<InvalidOperationException>(() => new InterServiceTokenService("   "));
            Assert.Throws<InvalidOperationException>(() =>
                new InterServiceTokenService(InterServiceTokenService.DefaultDevPlaceholderSecret));

            var prodService = new InterServiceTokenService("Super-Strong-Production-Secret-Key-At-Least-32-Chars!");
            string token = prodService.GenerateToken("SSO");
            Assert.True(prodService.ValidateToken(token, out var principal));
            Assert.Equal("SSO", principal?.FindFirst("service_name")?.Value);

            // Dev/Test backward compatibility
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            var devService = new InterServiceTokenService("");
            string devToken = devService.GenerateToken("AccountService");
            Assert.True(devService.ValidateToken(devToken, out var devPrincipal));
            Assert.Equal("AccountService", devPrincipal?.FindFirst("service_name")?.Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", originalEnv);
        }
    }

    [Fact]
    public void CommonProgram_ResolveAndValidateInterServiceSecret_EnforcesNonDefaultOutsideDevelopment()
    {
        // Non-Development environments (Staging, Production, unset) must reject null, whitespace, and default placeholder.
        Assert.Throws<InvalidOperationException>(() =>
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: false, interServiceSecret: null));
        Assert.Throws<InvalidOperationException>(() =>
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: false, interServiceSecret: ""));
        Assert.Throws<InvalidOperationException>(() =>
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: false, interServiceSecret: "   "));
        Assert.Throws<InvalidOperationException>(() =>
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: false, InterServiceTokenService.DefaultDevPlaceholderSecret));

        const string customSecret = "Prod-Secret-Key-At-Least-32-Chars-Strong-Value!";
        Assert.Equal(
            customSecret,
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: false, customSecret));

        // Development allows fallback to default placeholder for local DX.
        Assert.Equal(
            InterServiceTokenService.DefaultDevPlaceholderSecret,
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: true, interServiceSecret: null));
        Assert.Equal(
            InterServiceTokenService.DefaultDevPlaceholderSecret,
            CommonProgram.ResolveAndValidateInterServiceSecret(isDevelopment: true, InterServiceTokenService.DefaultDevPlaceholderSecret));
    }

    [Fact]
    public async Task RateLimiter_AuthStrictPolicy_Enforces10ReqPerMin_AndReturns429WithRetryAfter()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(CommonProgram.ConfigureDefaultRateLimiter);

        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapGet("/auth/login", () => Results.Ok("ok"))
            .RequireRateLimiting(CommonProgram.RateLimitPolicyAuthStrict);
        app.MapGet("/api/ping", () => Results.Ok("pong"))
            .RequireRateLimiting(CommonProgram.RateLimitPolicyApiDefault);

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            string address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();

            using var client = new HttpClient { BaseAddress = new Uri(address) };

            // First 10 requests succeed under auth-strict (10 req/min)
            for (int i = 0; i < 10; i++)
            {
                using var okResp = await client.GetAsync("/auth/login");
                Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
            }

            // 11th request must be rejected with 429 Too Many Requests + Retry-After header
            using var throttledResp = await client.GetAsync("/auth/login");
            Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);
            Assert.True(throttledResp.Headers.Contains("Retry-After"));

            // api-default policy is registered and allows normal traffic
            using var apiResp = await client.GetAsync("/api/ping");
            Assert.Equal(HttpStatusCode.OK, apiResp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task YugaByteDriver_RemovesHardcodedPassword_AndThrowsWhenCredentialsMissing()
    {
        string built = YugaByteDriver.BuildConnectionString("10.0.0.1:5433,10.0.0.2:5433");
        Assert.DoesNotContain("Password=yugabyte", built, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("User Id=yugabyte", built, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Host=10.0.0.1:5433,10.0.0.2:5433;", built);
        Assert.Contains("Load Balance Hosts=true;", built);
        Assert.True(new NpgsqlConnectionStringBuilder(built).LoadBalanceHosts);
        string hardened = YugaByteDriver.HardenConnectionString(built);
        Assert.True(new NpgsqlConnectionStringBuilder(hardened).LoadBalanceHosts);

        // Missing connection string -> InvalidOperationException
        var emptyOption = new YugaByteConnectOption().SetConnectionString("");
        var emptyDriver = new YugaByteDriver(emptyOption);
        await Assert.ThrowsAsync<InvalidOperationException>(() => emptyDriver.ConnectAsync(CancellationToken.None));

        // Missing credentials -> InvalidOperationException
        var noCredsOption = new YugaByteConnectOption().SetConnectionString("Host=127.0.0.1;Port=5433;Database=yugabyte;");
        var noCredsDriver = new YugaByteDriver(noCredsOption);
        await Assert.ThrowsAsync<InvalidOperationException>(() => noCredsDriver.ConnectAsync(CancellationToken.None));
    }
}
