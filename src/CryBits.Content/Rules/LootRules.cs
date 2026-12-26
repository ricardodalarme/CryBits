using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// Integer loot tuning applied to every loot roll.
/// </summary>
/// <remarks>A <see langword="default"/> instance is invalid; use the constructor.</remarks>
public readonly record struct LootRules
{
    /// <summary>Creates loot rules.</summary>
    /// <param name="globalChanceMultiplierPerMille">
    /// The global drop-chance multiplier in parts per thousand. Must not be negative; 1000 is neutral
    /// and zero disables every drop.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="globalChanceMultiplierPerMille"/> is negative.</exception>
    [JsonConstructor]
    public LootRules(int globalChanceMultiplierPerMille)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(globalChanceMultiplierPerMille);

        GlobalChanceMultiplierPerMille = globalChanceMultiplierPerMille;
    }

    /// <summary>The global drop-chance multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int GlobalChanceMultiplierPerMille { get; }
}
