namespace CryBits.Persistence.Models;

/// <summary>
/// One content-defined stat value of a durable character, stored by its stable key.
/// </summary>
/// <remarks>
/// The key is the stat's authored key, such as <c>luck</c>, never its catalog index, so a content
/// reorder cannot attach a saved value to another stat. A key that the loaded content no longer defines
/// is reported when the character spawns and is otherwise ignored.
/// </remarks>
/// <param name="Key">The stable stat key.</param>
/// <param name="Value">The allocated points.</param>
public sealed record StatValueState(string Key, int Value)
{
    /// <summary>The stable stat key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string Key { get; init; } = string.IsNullOrWhiteSpace(Key)
        ? throw new ArgumentException("A saved stat needs a key.", nameof(Key))
        : Key;
}
