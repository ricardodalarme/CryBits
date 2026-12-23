namespace CryBits.Persistence.Models;

/// <summary>
/// One content-defined vital pool of a durable character, stored by its stable key.
/// </summary>
/// <remarks>
/// The key is the vital's authored key, such as <c>stamina</c>, never its catalog index, so a content
/// reorder cannot attach a saved pool to another vital. A key the loaded content no longer defines is
/// reported when the character spawns and is otherwise ignored.
/// </remarks>
/// <param name="Key">The stable vital key.</param>
/// <param name="Value">The current value of the pool.</param>
public sealed record CustomVitalState(string Key, int Value)
{
    /// <summary>The stable vital key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string Key { get; init; } = string.IsNullOrWhiteSpace(Key)
        ? throw new ArgumentException("A saved vital needs a key.", nameof(Key))
        : Key;

    /// <summary>The current value, never negative.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int Value { get; init; } = Value < 0
        ? throw new ArgumentOutOfRangeException(nameof(Value), Value, "A saved vital value must not be negative.")
        : Value;
}
