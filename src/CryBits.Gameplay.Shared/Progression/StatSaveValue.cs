namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// One content-defined stat value as a character snapshot carries it for saving.
/// </summary>
/// <remarks>
/// The value is the allocated points of the stat, stored by its stable key so a save never depends on
/// the catalog index of the stat (ADR-071).
/// </remarks>
/// <param name="Key">The stable stat key, such as <c>luck</c>.</param>
/// <param name="Value">The allocated points.</param>
public sealed record StatSaveValue(string Key, int Value)
{
    /// <summary>The stable stat key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string Key { get; init; } = string.IsNullOrWhiteSpace(Key)
        ? throw new ArgumentException("A saved stat needs a key.", nameof(Key))
        : Key;
}
