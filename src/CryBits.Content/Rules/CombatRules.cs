using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Combat;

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
    /// <param name="attackWindUpTicks">The ticks from an attack starting until its blow lands. Must not be negative.</param>
    /// <param name="attackHitTicks">The ticks the hit phase lasts. Must be at least one.</param>
    /// <param name="attackRecoveryTicks">The ticks after the hit before another attack may start. Must not be negative.</param>
    /// <param name="attackRangeTiles">The attack reach in tiles. Must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    [JsonConstructor]
    public CombatRules(
        int baseDamage,
        int defenseScale,
        int criticalChancePerMille,
        int criticalMultiplierPerMille,
        int attackWindUpTicks,
        int attackHitTicks,
        int attackRecoveryTicks,
        int attackRangeTiles
    )
    {
        BaseDamage = baseDamage;
        DefenseScale = defenseScale;
        CriticalChancePerMille = criticalChancePerMille;
        CriticalMultiplierPerMille = criticalMultiplierPerMille;
        AttackWindUpTicks = attackWindUpTicks;
        AttackHitTicks = attackHitTicks;
        AttackRecoveryTicks = attackRecoveryTicks;
        AttackRangeTiles = attackRangeTiles;
    }

    /// <summary>
    /// A formula for the damage of one swing before critical hits and resistances, or
    /// <see langword="null"/> for base damage plus strength minus scaled endurance. It can read
    /// <c>base</c>, the attacker's stats and <c>target.</c> stats; the result is at least 1.
    /// </summary>
    public string? DamageFormula
    {
        get;
        init => field = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>When true, attacks roll accuracy against <see cref="BaseHitChancePerMille"/>.</summary>
    public bool EnableAccuracy { get; init; }

    /// <summary>Base hit chance in per mille (0..1000) when <see cref="EnableAccuracy"/> is true.</summary>
    public int BaseHitChancePerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    } = 950;

    /// <summary>When true, targets can dodge based on agility.</summary>
    public bool EnableDodge { get; init; }

    /// <summary>Dodge chance in per mille per point of agility (capped at 500 = 50%).</summary>
    public int DodgePerAgilityPerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    } = 10;

    /// <summary>When true, targets can passively block hits.</summary>
    public bool EnableBlock { get; init; }

    /// <summary>Passive block chance in per mille (0..1000) when <see cref="EnableBlock"/> is true.</summary>
    public int BlockChancePerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    } = 100;

    /// <summary>Damage reduction in per mille (0..1000) when a hit is blocked.</summary>
    public int BlockReductionPerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    } = 500;

    /// <summary>Symmetric random damage spread in per mille (0..500; 100 = +/- 10%).</summary>
    public int RandomSpreadPerMille
    {
        get;
        init => field = Within(value, 0, 500);
    }

    /// <summary>Bonus damage in per mille (0..1000) when attacking from behind the target.</summary>
    public int BackAttackBonusPerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    }

    /// <summary>Damage scale in per mille per level difference (0..100; capped at +/- 300‰).</summary>
    public int LevelDifferenceScalePerMille
    {
        get;
        init => field = Within(value, 0, 100);
    }

    /// <summary>Minimum damage dealt by a non-immune, non-absorbed hit (default 1).</summary>
    public int MinimumDamage
    {
        get;
        init => field = Within(value, 0, int.MaxValue);
    } = 1;

    /// <summary>Default fraction of defence ignored in per mille (0..1000).</summary>
    public int ArmorPenetrationPerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    }

    /// <summary>The flat damage added before defense.</summary>
    public int BaseDamage
    {
        get;
        init => field = Within(value, 0, int.MaxValue);
    }

    /// <summary>The defense contribution scale.</summary>
    public int DefenseScale
    {
        get;
        init => field = Within(value, 0, int.MaxValue);
    }

    /// <summary>The critical chance in parts per thousand.</summary>
    public int CriticalChancePerMille
    {
        get;
        init => field = Within(value, 0, 1000);
    }

    /// <summary>The critical damage multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int CriticalMultiplierPerMille
    {
        get;
        init => field = Within(value, 1000, int.MaxValue);
    }

    /// <summary>The ticks from an attack starting until its blow lands.</summary>
    public int AttackWindUpTicks
    {
        get;
        init => field = Within(value, 0, int.MaxValue);
    }

    /// <summary>The ticks the hit phase lasts; the blow lands on its first tick.</summary>
    public int AttackHitTicks
    {
        get;
        init => field = Within(value, 1, int.MaxValue);
    }

    /// <summary>The ticks after the hit before another attack may start.</summary>
    public int AttackRecoveryTicks
    {
        get;
        init => field = Within(value, 0, int.MaxValue);
    }

    /// <summary>The ticks from one attack starting to the next: wind-up, hit and recovery together.</summary>
    [JsonIgnore]
    public int AttackCycleTicks =>
        (int)Math.Min(int.MaxValue, (long)AttackWindUpTicks + AttackHitTicks + AttackRecoveryTicks);

    /// <summary>
    /// What a swing without a weapon profile reaches: <see cref="WeaponShape.Target"/>,
    /// <see cref="WeaponShape.Arc"/>, <see cref="WeaponShape.Line"/> or <see cref="WeaponShape.Circle"/>.
    /// </summary>
    public WeaponShape AttackShape
    {
        get;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown attack shape.");
            }

            field = value;
        }
    }

    /// <summary>The attack reach in tiles.</summary>
    public int AttackRangeTiles
    {
        get;
        init => field = Within(value, 1, int.MaxValue);
    }

    private static int Within(
        int value,
        int lowest,
        int highest,
        [System.Runtime.CompilerServices.CallerMemberName] string name = ""
    ) =>
        value >= lowest && value <= highest
            ? value
            : throw new ArgumentOutOfRangeException(
                name,
                value,
                highest == int.MaxValue
                    ? FormattableString.Invariant($"The value must be {lowest} or more.")
                    : FormattableString.Invariant($"The value must be from {lowest} to {highest}.")
            );
}
