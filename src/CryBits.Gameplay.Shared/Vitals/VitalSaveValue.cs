namespace CryBits.Gameplay.Shared.Vitals;

/// <summary>
/// One content-defined vital pool value as a character snapshot carries it for saving.
/// </summary>
/// <remarks>
/// The value is stored by the vital's stable key, never by its catalog index, so a content reorder
/// cannot attach a saved pool to another vital. The maximum is derived from content when the character
/// spawns.
/// </remarks>
/// <param name="Key">The stable vital key, such as <c>stamina</c>.</param>
/// <param name="Value">The current value of the pool.</param>
public sealed record VitalSaveValue(string Key, int Value)
{
    /// <summary>The stable vital key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string Key { get; init; } = string.IsNullOrWhiteSpace(Key)
        ? throw new ArgumentException("A saved vital needs a key.", nameof(Key))
        : Key;
}
