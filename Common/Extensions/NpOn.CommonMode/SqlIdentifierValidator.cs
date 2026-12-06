using System.Text.RegularExpressions;

namespace Common.Extensions.NpOn.CommonMode;

/// <summary>
/// Strict whitelist validator for dynamic SQL/CQL/Cypher identifiers (table, column, keyspace names)
/// to eliminate CWE-89 SQL/CQL Injection when identifiers cannot be parameterized.
/// </summary>
public static partial class SqlIdentifierValidator
{
    [GeneratedRegex("^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex SafeIdentifierRegex();

    [GeneratedRegex("^[a-zA-Z_][a-zA-Z0-9_]*(\\.[a-zA-Z_][a-zA-Z0-9_]*)?$", RegexOptions.Compiled)]
    private static partial Regex SafeQualifiedIdentifierRegex();

    public static bool IsValidIdentifier(string? identifier) =>
        !string.IsNullOrWhiteSpace(identifier) && SafeIdentifierRegex().IsMatch(identifier);

    public static bool IsValidQualifiedIdentifier(string? identifier) =>
        !string.IsNullOrWhiteSpace(identifier) && SafeQualifiedIdentifierRegex().IsMatch(identifier);

    public static string EnsureValidIdentifier(string? identifier, string paramName = "identifier")
    {
        if (!IsValidIdentifier(identifier))
            throw new ArgumentException($"Unsafe or invalid database identifier '{identifier}'.", paramName);
        return identifier!;
    }

    public static string EnsureValidQualifiedIdentifier(string? identifier, string paramName = "identifier")
    {
        if (!IsValidQualifiedIdentifier(identifier))
            throw new ArgumentException($"Unsafe or invalid qualified database identifier '{identifier}'.", paramName);
        return identifier!;
    }
}
