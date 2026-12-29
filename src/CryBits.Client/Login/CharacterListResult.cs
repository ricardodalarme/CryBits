namespace CryBits.Client.Login;

/// <summary>The characters of the account, or why they could not be listed.</summary>
/// <param name="Characters">The characters.</param>
/// <param name="Error">The player-safe failure, or <see langword="null"/>.</param>
public sealed record CharacterListResult(IReadOnlyList<AccountCharacter> Characters, string? Error)
{
    /// <summary>Returns whether the list was read.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Creates a successful result.</summary>
    /// <param name="characters">The characters.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Ok(IReadOnlyList<AccountCharacter> characters) => new(characters, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Fail(string error) => new([], error);
}
