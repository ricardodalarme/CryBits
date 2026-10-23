namespace CryBits.Content.Rules;

/// <summary>
/// The complete set of integer game tunables carried by a content snapshot.
/// </summary>
/// <remarks>
/// <para>
/// Rules contain values only: no delegates, no formulas, and no floating point. Systems interpret
/// them with integer arithmetic so every host reaches the same result.
/// </para>
/// <para>
/// A <see langword="default"/> instance is invalid because every nested rule rejects its default
/// values. Use <see cref="Default"/> or construct each rule explicitly.
/// </para>
/// </remarks>
/// <param name="Movement">The movement tunables.</param>
/// <param name="Combat">The combat tunables.</param>
/// <param name="Vitals">The vital regeneration tunables.</param>
/// <param name="Progression">The character progression tunables.</param>
/// <param name="Loot">The loot tunables.</param>
/// <param name="Shops">The shop price tunables.</param>
public readonly record struct GameRules(
    MovementRules Movement,
    CombatRules Combat,
    VitalsRules Vitals,
    ProgressionRules Progression,
    LootRules Loot,
    ShopRules Shops)
{
    /// <summary>
    /// The baseline rules used by an empty content snapshot.
    /// </summary>
    /// <remarks>
    /// Walk 32 and run 64 world units per tick with a 3:2 diagonal cost, base damage 10, 5% critical
    /// chance at 1500 per mille, a 10-tick attack cooldown and one-tile reach, regeneration every 30
    /// ticks, experience 100 growing by 1500 per mille up to level 99, three attribute points per
    /// level with full party sharing, neutral loot and buy multipliers, and a half-price sell
    /// multiplier.
    /// </remarks>
    public static GameRules Default { get; } = new(
        new MovementRules(32, 64, 3, 2),
        new CombatRules(10, 1, 50, 1500, 10, 1),
        new VitalsRules(30, 1, 1),
        new ProgressionRules(100, 1500, 99, 3, 100),
        new LootRules(1000),
        new ShopRules(1000, 500));
}
