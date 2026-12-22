using System.Security.Cryptography;
using System.Text;

namespace CryBits.Server.Auth;

/// <summary>Generates and normalizes one-time account recovery codes.</summary>
/// <remarks>
/// A code has 80 bits of randomness from <see cref="RandomNumberGenerator"/> and is written as four
/// groups of four upper-case characters from an alphabet without look-alike characters. It is shown
/// once when the account is created; only its hash is stored.
/// </remarks>
public static class RecoveryCodes
{
    /// <summary>The number of characters in a recovery code, not counting separators.</summary>
    public const int CharacterCount = 16;

    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>Generates a new recovery code in <c>XXXX-XXXX-XXXX-XXXX</c> form.</summary>
    /// <returns>The plaintext recovery code.</returns>
    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(bytes);
        Span<char> characters = stackalloc char[CharacterCount];
        var buffer = 0;
        var bits = 0;
        var index = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5 && index < CharacterCount)
            {
                bits -= 5;
                characters[index++] = Alphabet[(buffer >> bits) & 31];
            }
        }

        var raw = new string(characters);
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..12]}-{raw[12..]}";
    }

    /// <summary>Normalizes a typed recovery code for comparison.</summary>
    /// <param name="code">The code as typed, or <see langword="null"/>.</param>
    /// <returns>The code without spaces or hyphens, upper-cased.</returns>
    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(CharacterCount);
        foreach (var character in code)
        {
            if (character is '-' or ' ' or '\t')
            {
                continue;
            }

            builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}
