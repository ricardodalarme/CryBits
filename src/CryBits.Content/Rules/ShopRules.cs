using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// Integer shop price multipliers.
/// </summary>
/// <remarks>A <see langword="default"/> instance is invalid; use the constructor.</remarks>
public readonly record struct ShopRules
{
    /// <summary>Creates shop rules.</summary>
    /// <param name="buyMultiplierPerMille">
    /// The multiplier applied when a character buys an item, in parts per thousand. Must not be
    /// negative; 1000 means the listed price is paid in full.
    /// </param>
    /// <param name="sellMultiplierPerMille">
    /// The multiplier applied when a character sells an item, in parts per thousand. Must not be
    /// negative; 500 means half the listed price is returned.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A multiplier is negative.</exception>
    [JsonConstructor]
    public ShopRules(int buyMultiplierPerMille, int sellMultiplierPerMille)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(buyMultiplierPerMille);
        ArgumentOutOfRangeException.ThrowIfNegative(sellMultiplierPerMille);

        BuyMultiplierPerMille = buyMultiplierPerMille;
        SellMultiplierPerMille = sellMultiplierPerMille;
    }

    /// <summary>The buy price multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int BuyMultiplierPerMille { get; }

    /// <summary>The sell price multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int SellMultiplierPerMille { get; }
}
