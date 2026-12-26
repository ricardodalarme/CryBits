using System.Security.Cryptography;

namespace CryBits.Server.Accounts;

/// <summary>Generates and normalizes single-use account recovery tokens.</summary>
/// <remarks>
/// A token is 256 bits from <see cref="RandomNumberGenerator"/>, written as unpadded base64url. It is
/// returned once and only its hash is stored; a caller passes the typed value through
/// <see cref="Normalize"/> before hashing or verification.
/// </remarks>
public static class RecoveryTokens
{
    /// <summary>The number of random bytes in a token.</summary>
    public const int TokenByteLength = 32;

    /// <summary>Generates a new recovery token.</summary>
    /// <returns>The opaque token text.</returns>
    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[TokenByteLength];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>Normalizes a typed token for hashing and comparison.</summary>
    /// <param name="token">The token as typed, or <see langword="null"/>.</param>
    /// <returns>The trimmed token, or an empty string.</returns>
    public static string Normalize(string? token) =>
        string.IsNullOrWhiteSpace(token) ? string.Empty : token.Trim();
}
