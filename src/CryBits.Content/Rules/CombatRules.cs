using System.Text.Json.Serialization;
using CryBits.Content.Definitions;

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
        int attackRangeTiles)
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

    private readonly int _baseHit = 950;

    /// <summary>Base hit chance in per mille (0..1000) when <see cref="EnableAccuracy"/> is true.</summary>
    public int BaseHitChancePerMille
    {
        get => _baseHit;
        init => _baseHit = Within(value, 0, 1000);
    }

    /// <summary>When true, targets can dodge based on agility.</summary>
    public bool EnableDodge { get; init; }

    private readonly int _dodge = 10;

    /// <summary>Dodge chance in per mille per point of agility (capped at 500 = 50%).</summary>
    public int DodgePerAgilityPerMille
    {
        get => _dodge;
        init => _dodge = Within(value, 0, 1000);
    }

    /// <summary>When true, targets can passively block hits.</summary>
    public bool EnableBlock { get; init; }

    private readonly int _blockChance = 100;

    /// <summary>Passive block chance in per mille (0..1000) when <see cref="EnableBlock"/> is true.</summary>
    public int BlockChancePerMille
    {
        get => _blockChance;
        init => _blockChance = Within(value, 0, 1000);
    }

    private readonly int _blockReduction = 500;

    /// <summary>Damage reduction in per mille (0..1000) when a hit is blocked.</summary>
    public int BlockReductionPerMille
    {
        get => _blockReduction;
        init => _blockReduction = Within(value, 0, 1000);
    }

    private readonly int _spread;

    /// <summary>Symmetric random damage spread in per mille (0..500; 100 = +/- 10%).</summary>
    public int RandomSpreadPerMille
    {
        get => _spread;
        init => _spread = Within(value, 0, 500);
    }

    private readonly int _back;

    /// <summary>Bonus damage in per mille (0..1000) when attacking from behind the target.</summary>
    public int BackAttackBonusPerMille
    {
        get => _back;
        init => _back = Within(value, 0, 1000);
    }

    private readonly int _levelDiff;

    /// <summary>Damage scale in per mille per level difference (0..100; capped at +/- 300‰).</summary>
    public int LevelDifferenceScalePerMille
    {
        get => _levelDiff;
        init => _levelDiff = Within(value, 0, 100);
    }

    private readonly int _minimum = 1;

    /// <summary>Minimum damage dealt by a non-immune, non-absorbed hit (default 1).</summary>
    public int MinimumDamage
    {
        get => _minimum;
        init => _minimum = Within(value, 0, int.MaxValue);
    }

    private readonly int _penetration;

    /// <summary>Default fraction of defence ignored in per mille (0..1000).</summary>
    public int ArmorPenetrationPerMille
    {
        get => _penetration;
        init => _penetration = Within(value, 0, 1000);
    }

    private readonly int _baseDamage;

    /// <summary>The flat damage added before defense.</summary>
    public int BaseDamage
    {
        get => _baseDamage;
        init => _baseDamage = Within(value, 0, int.MaxValue);
    }

    private readonly int _defenseScale;

    /// <summary>The defense contribution scale.</summary>
    public int DefenseScale
    {
        get => _defenseScale;
        init => _defenseScale = Within(value, 0, int.MaxValue);
    }

    private readonly int _critChance;

    /// <summary>The critical chance in parts per thousand.</summary>
    public int CriticalChancePerMille
    {
        get => _critChance;
        init => _critChance = Within(value, 0, 1000);
    }

    private readonly int _critMultiplier;

    /// <summary>The critical damage multiplier in parts per thousand, where 1000 is neutral.</summary>
    public int CriticalMultiplierPerMille
    {
        get => _critMultiplier;
        init => _critMultiplier = Within(value, 1000, int.MaxValue);
    }

    private readonly int _windUp;

    /// <summary>The ticks from an attack starting until its blow lands.</summary>
    public int AttackWindUpTicks
    {
        get => _windUp;
        init => _windUp = Within(value, 0, int.MaxValue);
    }

    private readonly int _hit;

    /// <summary>The ticks the hit phase lasts; the blow lands on its first tick.</summary>
    public int AttackHitTicks
    {
        get => _hit;
        init => _hit = Within(value, 1, int.MaxValue);
    }

    private readonly int _recovery;

    /// <summary>The ticks after the hit before another attack may start.</summary>
    public int AttackRecoveryTicks
    {
        get => _recovery;
        init => _recovery = Within(value, 0, int.MaxValue);
    }

    /// <summary>The ticks from one attack starting to the next: wind-up, hit and recovery together.</summary>
    [JsonIgnore]
    public int AttackCycleTicks =>
        (int)Math.Min(int.MaxValue, (long)AttackWindUpTicks + AttackHitTicks + AttackRecoveryTicks);

    private readonly WeaponShape _attackShape;

    /// <summary>
    /// What a swing without a weapon profile reaches: <see cref="WeaponShape.Target"/>,
    /// <see cref="WeaponShape.Arc"/>, <see cref="WeaponShape.Line"/> or <see cref="WeaponShape.Circle"/>.
    /// </summary>
    public WeaponShape AttackShape
    {
        get => _attackShape;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown attack shape.");
            }

            _attackShape = value;
        }
    }

    private readonly int _range;

    /// <summary>The attack reach in tiles.</summary>
    public int AttackRangeTiles
    {
        get => _range;
        init => _range = Within(value, 1, int.MaxValue);
    }

    private static int Within(
        int value,
        int lowest,
        int highest,
        [System.Runtime.CompilerServices.CallerMemberName] string name = "") =>
        value >= lowest && value <= highest
            ? value
            : throw new ArgumentOutOfRangeException(
                name,
                value,
                highest == int.MaxValue
                    ? FormattableString.Invariant($"The value must be {lowest} or more.")
                    : FormattableString.Invariant($"The value must be from {lowest} to {highest}."));
}
