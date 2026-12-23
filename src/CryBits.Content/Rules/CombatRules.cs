namespace CryBits.Content.Rules;

/// <summary>
/// Integer combat tunables used by the deterministic damage resolution.
/// </summary>
/// <remarks>A <see langword="default"/> instance is invalid; use the constructor.</remarks>
public readonly record struct CombatRules
{
    /// <summary>Creates combat rules.</summary>
    /// <param name="baseDamage">The flat damage added before defense. Must not be negative.</param>
    /// <param name="defenseScale">The defense contribution scale. Must not be negative.</param>
    /// <param name="criticalChancePerMille">The critical chance in parts per thousand, from 0 to 1000.</param>
    /// <param name="criticalMultiplierPerMille">
    /// The critical damage multiplier in parts per thousand. Must be at least 1000 so a critical hit
    /// never reduces damage.
    /// </param>
    /// <param name="attackCooldownTicks">The number of ticks between attacks. Must not be negative.</param>
    /// <param name="attackRangeTiles">The attack reach in tiles. Must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public CombatRules(
        int baseDamage,
        int defenseScale,
        int criticalChancePerMille,
        int criticalMultiplierPerMille,
        int attackCooldownTicks,
        int attackRangeTiles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(baseDamage);
        ArgumentOutOfRangeException.ThrowIfNegative(defenseScale);

        if (criticalChancePerMille is < 0 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(criticalChancePerMille),
                criticalChancePerMille,
                "The critical chance must be between 0 and 1000 parts per thousand.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(criticalMultiplierPerMille, 1000);
        ArgumentOutOfRangeException.ThrowIfNegative(attackCooldownTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attackRangeTiles);

        BaseDamage = baseDamage;
        DefenseScale = defenseScale;
        CriticalChancePerMille = criticalChancePerMille;
        CriticalMultiplierPerMille = criticalMultiplierPerMille;
        AttackCooldownTicks = attackCooldownTicks;
        AttackRangeTiles = attackRangeTiles;
    }

    /// <summary>
    /// A formula for the damage of one swing before critical hits and resistances, or
    /// <see langword="null"/> for base damage plus strength minus scaled endurance. It can read
    /// <c>base</c>, the attacker's stats and <c>target.</c> stats; the result is at least 1.
    /// </summary>
    public string? DamageFormula { get; init; }

    /// <summary>The flat damage added before defense.</summary>
    public int BaseDamage { get; }

    /// <summary>The defense contribution scale.</summary>
    public int DefenseScale { get; }

    /// <summary>The critical chance in parts per thousand.</summary>
    public int CriticalChancePerMille { get; }

    /// <summary>The critical damage multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int CriticalMultiplierPerMille { get; }

    /// <summary>The number of ticks between attacks.</summary>
    public int AttackCooldownTicks { get; }

    /// <summary>The attack reach in tiles.</summary>
    public int AttackRangeTiles { get; }
}
