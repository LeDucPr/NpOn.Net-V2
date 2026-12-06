using System.Security.Cryptography;
using System.Text;

namespace Common.Extensions.NpOn.CommonMode;

/// <summary>
/// Cryptographically strong password hashing, constant-time verification (CWE-208),
/// and CSPRNG password generation (CWE-338).
/// Format: v2$&lt;iterations&gt;$&lt;base64-salt&gt;$&lt;base64-subkey&gt; (PBKDF2-HMAC-SHA256, 600,000 iterations).
/// Supports constant-time verification of legacy MD5+PBKDF2-SHA1 hashes for seamless migration.
/// </summary>
public static class PasswordSecurityMode
{
    public const string CurrentFormatPrefix = "v2$";
    public const int DefaultIterations = 600_000;
    public const int SaltSizeBytes = 16;
    public const int SubkeySizeBytes = 32;

    /// <summary>
    /// Hashes a plaintext password using PBKDF2-HMAC-SHA256 with a unique 128-bit CSPRNG salt.
    /// </summary>
    public static string HashPassword(string password, int iterations = DefaultIterations)
    {
        if (string.IsNullOrWhiteSpace(password))
            return string.Empty;

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] subkey = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            SubkeySizeBytes);

        return $"{CurrentFormatPrefix}{iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(subkey)}";
    }

    /// <summary>
    /// Verifies a plaintext password (or pre-hashed legacy token) against a stored hash
    /// using constant-time comparison (CryptographicOperations.FixedTimeEquals) to prevent timing attacks.
    /// </summary>
    public static bool VerifyPassword(string inputPassword, string? storedHash, string? legacyStaticSalt = null)
    {
        if (string.IsNullOrWhiteSpace(inputPassword) || string.IsNullOrWhiteSpace(storedHash))
            return false;

        // V2 format: v2$<iterations>$<saltB64>$<hashB64>
        if (storedHash.StartsWith(CurrentFormatPrefix, StringComparison.Ordinal))
        {
            string[] parts = storedHash.Split('$');
            if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations) || iterations < 10_000)
                return false;

            try
            {
                byte[] salt = Convert.FromBase64String(parts[2]);
                byte[] expectedSubkey = Convert.FromBase64String(parts[3]);
                byte[] actualSubkey = Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(inputPassword),
                    salt,
                    iterations,
                    HashAlgorithmName.SHA256,
                    expectedSubkey.Length);

                return CryptographicOperations.FixedTimeEquals(actualSubkey, expectedSubkey);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // Legacy compatibility path (also strictly constant-time via FixedTimeEquals):
        // Case 1: Caller already sent legacy hash (e.g. from older client/gateway)
        byte[] storedBytes = Encoding.UTF8.GetBytes(storedHash);
        byte[] inputBytes = Encoding.UTF8.GetBytes(inputPassword);
        if (storedBytes.Length == inputBytes.Length &&
            CryptographicOperations.FixedTimeEquals(inputBytes, storedBytes))
        {
            return true;
        }

        // Case 2: Caller sent plaintext password while DB still holds legacy MD5+PBKDF2-SHA1(369) hash
        if (!string.IsNullOrEmpty(legacyStaticSalt))
        {
            string legacyComputed = ComputeLegacyHash(inputPassword, legacyStaticSalt);
            byte[] legacyBytes = Encoding.UTF8.GetBytes(legacyComputed);
            if (storedBytes.Length == legacyBytes.Length &&
                CryptographicOperations.FixedTimeEquals(legacyBytes, storedBytes))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true if the stored hash uses a legacy algorithm and should be transparently upgraded on login.
    /// </summary>
    public static bool NeedsRehash(string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(storedHash))
            return true;
        return !storedHash.StartsWith(CurrentFormatPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Generates a cryptographically secure random password using RandomNumberGenerator (CWE-338).
    /// </summary>
    public static string GenerateSecurePassword(int length = 20)
    {
        const string lowerChars = "abcdefghijklmnopqrstuvwxyz";
        const string upperChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string digits = "0123456789";
        const string specialChars = "!@#$%^&*()-_=+[]{};:,.<>?";
        const string allChars = lowerChars + upperChars + digits + specialChars;
        const int minChars = 8;

        if (length < minChars)
            throw new ArgumentException($"Password length must be at least {minChars}.", nameof(length));

        char[] result = new char[length];
        result[0] = lowerChars[RandomNumberGenerator.GetInt32(lowerChars.Length)];
        result[1] = upperChars[RandomNumberGenerator.GetInt32(upperChars.Length)];
        result[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        result[3] = specialChars[RandomNumberGenerator.GetInt32(specialChars.Length)];

        for (int i = 4; i < length; i++)
            result[i] = allChars[RandomNumberGenerator.GetInt32(allChars.Length)];

        // Fisher-Yates shuffle using CSPRNG
        for (int i = result.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }

        return new string(result);
    }

    private static string ComputeLegacyHash(string password, string staticSalt)
    {
        string md5Hex = Convert.ToHexString(MD5.HashData(Encoding.ASCII.GetBytes(password))).ToLowerInvariant();
        byte[] salt = Encoding.UTF8.GetBytes(staticSalt);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(md5Hex, salt, 369, HashAlgorithmName.SHA1, 20);
        return Convert.ToBase64String(hash);
    }
}
