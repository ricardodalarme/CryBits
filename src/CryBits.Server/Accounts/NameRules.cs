using System.Globalization;
using System.Text;
using CryBits.Networking.Messages;

namespace CryBits.Server.Accounts;

/// <summary>The rules for account names, passwords and character names.</summary>
/// <remarks>
/// Account and character names are ASCII, so two names that look alike cannot use different scripts or
/// accented letters. Names are normalized with compatibility normalization, combining marks removed, and
/// upper-cased, so login lookup is stable across case and diacritic differences.
/// </remarks>
public static class NameRules
{
    /// <summary>The shortest account or character name.</summary>
    public const int MinNameLength = 3;

    /// <summary>The longest account name.</summary>
    public const int MaxUsernameLength = 20;

    /// <summary>The longest character name.</summary>
    public const int MaxCharacterNameLength = 16;

    /// <summary>The shortest password.</summary>
    public const int MinPasswordLength = 8;

    /// <summary>The longest password, which bounds the hashing work a peer can ask for.</summary>
    public const int MaxPasswordLength = 128;

    private static readonly string[] Reserved = ["ADMIN", "ADMINISTRATOR", "GM", "MODERATOR", "SERVER", "SYSTEM"];

    /// <summary>Normalizes a name for uniqueness.</summary>
    /// <param name="name">The name as typed.</param>
    /// <returns>The trimmed, compatibility-normalized, diacritic-free upper-case form.</returns>
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var decomposed = name.Trim().Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (
                CharUnicodeInfo.GetUnicodeCategory(character)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark
            )
            {
                continue;
            }

            builder.Append(character);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    /// <summary>Validates an account name and reports the exact rule that refused it.</summary>
    /// <param name="username">The name as typed.</param>
    /// <returns><see cref="AccountError.None"/> when the name is allowed, otherwise the rule that failed.</returns>
    public static AccountError ValidateUsername(string? username)
    {
        var name = username?.Trim() ?? string.Empty;
        var asciiAllowed = name.All(static character => char.IsAsciiLetterOrDigit(character) || character == '_');
        if (asciiAllowed)
        {
            var reserved = ValidateReserved(name);
            if (reserved != AccountError.None)
            {
                return reserved;
            }
        }

        if (name.Length < MinNameLength)
        {
            return AccountError.NameTooShort;
        }

        if (name.Length > MaxUsernameLength)
        {
            return AccountError.NameTooLong;
        }

        if (!asciiAllowed)
        {
            return ContainsLookAlikeCharacter(name)
                ? AccountError.NameLooksLikeAnother
                : AccountError.NameHasInvalidCharacters;
        }

        return AccountError.None;
    }

    /// <summary>Checks an account name: length, ASCII letters, digits and underscores, reserved words, and look-alikes.</summary>
    /// <param name="username">The name as typed.</param>
    /// <returns>Whether the name is allowed.</returns>
    public static bool IsValidUsername(string username) => ValidateUsername(username) == AccountError.None;

    /// <summary>Checks a character name: letters, digits, underscores and single inner spaces.</summary>
    /// <param name="name">The trimmed name.</param>
    /// <returns>Whether the name is allowed.</returns>
    public static bool IsValidCharacterName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length is >= MinNameLength and <= MaxCharacterNameLength
            && name == name.Trim()
            && !name.Contains("  ", StringComparison.Ordinal)
            && name.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or ' ')
            && ValidateReserved(name) == AccountError.None;
    }

    /// <summary>Checks a password length.</summary>
    /// <param name="password">The password.</param>
    /// <returns>Whether the length is allowed.</returns>
    public static bool IsValidPassword(string password) =>
        !string.IsNullOrWhiteSpace(password) && password.Length is >= MinPasswordLength and <= MaxPasswordLength;

    private static AccountError ValidateReserved(string name)
    {
        var normalized = Normalize(name);
        if (Reserved.Contains(normalized, StringComparer.Ordinal))
        {
            return AccountError.NameReserved;
        }

        var skeleton = Skeleton(normalized);
        return Reserved.Any(word => string.Equals(Skeleton(word), skeleton, StringComparison.Ordinal))
            ? AccountError.NameLooksLikeAnother
            : AccountError.None;
    }

    // Characters outside ASCII can be homoglyphs of ASCII letters (for example Cyrillic А or full-width
    // letters) or carry diacritics that look like a plain letter. Those are reported as look-alikes rather
    // than as ordinary bad characters, so the player gets a precise reason.
    private static bool ContainsLookAlikeCharacter(string name)
    {
        foreach (var character in name)
        {
            if (character <= 127)
            {
                continue;
            }

            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (
                category
                is UnicodeCategory.UppercaseLetter
                    or UnicodeCategory.LowercaseLetter
                    or UnicodeCategory.TitlecaseLetter
                    or UnicodeCategory.ModifierLetter
                    or UnicodeCategory.OtherLetter
                    or UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark
            )
            {
                return true;
            }
        }

        return false;
    }

    // Folds the ASCII digits that are commonly substituted for letters, so a reserved word written with a
    // digit cannot slip past the reserved-word check.
    private static string Skeleton(string normalized)
    {
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            builder.Append(
                character switch
                {
                    '0' => 'O',
                    '1' => 'I',
                    '2' => 'Z',
                    '3' => 'E',
                    '4' => 'A',
                    '5' => 'S',
                    '6' => 'G',
                    '7' => 'T',
                    '8' => 'B',
                    '9' => 'G',
                    _ => character,
                }
            );
        }

        return builder.ToString();
    }
}
