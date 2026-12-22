using System.Globalization;

namespace CryBits.Server.Auth;

/// <summary>The rules for account names, passwords and character names.</summary>
/// <remarks>Names are ASCII, so two names that look alike cannot use different letters.</remarks>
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
    /// <returns>The trimmed, upper-case form.</returns>
    public static string Normalize(string name) => name.Trim().ToUpper(CultureInfo.InvariantCulture);

    /// <summary>Checks an account name: letters, digits and underscores.</summary>
    /// <param name="username">The trimmed name.</param>
    /// <returns>Whether the name is allowed.</returns>
    public static bool IsValidUsername(string username) =>
        username.Length is >= MinNameLength and <= MaxUsernameLength
        && username.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && !Reserved.Contains(Normalize(username));

    /// <summary>Checks a character name: letters, digits, underscores and single inner spaces.</summary>
    /// <param name="name">The trimmed name.</param>
    /// <returns>Whether the name is allowed.</returns>
    public static bool IsValidCharacterName(string name) =>
        name.Length is >= MinNameLength and <= MaxCharacterNameLength
        && name == name.Trim()
        && !name.Contains("  ", StringComparison.Ordinal)
        && name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or ' ')
        && !Reserved.Contains(Normalize(name));

    /// <summary>Checks a password length.</summary>
    /// <param name="password">The password.</param>
    /// <returns>Whether the length is allowed.</returns>
    public static bool IsValidPassword(string password) =>
        !string.IsNullOrWhiteSpace(password) && password.Length is >= MinPasswordLength and <= MaxPasswordLength;
}
