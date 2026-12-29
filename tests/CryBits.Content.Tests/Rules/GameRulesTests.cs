using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;

namespace CryBits.Content.Tests.Rules;

/// <summary>Verifies game rule defaults and range validation.</summary>
public sealed class GameRulesTests
{
    /// <summary>The default rules expose the documented baseline values.</summary>
    [Fact]
    public void Default_rules_expose_documented_values()
    {
        var rules = GameRules.Default;

        Assert.Equal(64, rules.Movement.WalkUnitsPerTick);
        Assert.Equal(128, rules.Movement.RunUnitsPerTick);
        Assert.Equal(3, rules.Movement.DiagonalCostNumerator);
        Assert.Equal(2, rules.Movement.DiagonalCostDenominator);

        Assert.Equal(10, rules.Combat.BaseDamage);
        Assert.Equal(1, rules.Combat.DefenseScale);
        Assert.Equal(50, rules.Combat.CriticalChancePerMille);
        Assert.Equal(1500, rules.Combat.CriticalMultiplierPerMille);
        Assert.Equal(0, rules.Combat.AttackWindUpTicks);
        Assert.Equal(1, rules.Combat.AttackHitTicks);
        Assert.Equal(22, rules.Combat.AttackRecoveryTicks);
        Assert.Equal(23, rules.Combat.AttackCycleTicks);
        Assert.Equal(WeaponShape.Arc, rules.Combat.AttackShape);
        Assert.Equal(1, rules.Combat.AttackRangeTiles);

        Assert.Equal(30, rules.Vitals.RegenIntervalTicks);
        Assert.Equal(1, rules.Vitals.HpPerRegen);
        Assert.Equal(1, rules.Vitals.MpPerRegen);

        Assert.Equal(100, rules.Progression.BaseExperience);
        Assert.Equal(150, rules.Progression.ExperienceGrowthPerMille);
        Assert.Equal(99, rules.Progression.MaxLevel);
        Assert.Equal(3, rules.Progression.StatPointsPerLevel);
        Assert.Equal(100, rules.Progression.PartySharePercent);

        Assert.Equal(1000, rules.Loot.GlobalChanceMultiplierPerMille);
        Assert.Equal(1000, rules.Shops.BuyMultiplierPerMille);
        Assert.Equal(500, rules.Shops.SellMultiplierPerMille);
    }

    /// <summary>The default rule set is initialized, and defaulted nested rules are detected.</summary>
    [Fact]
    public void IsInitialized_distinguishes_default_rules()
    {
        Assert.True(GameRules.Default.IsInitialized);
        Assert.False(default(GameRules).IsInitialized);

        Assert.False((GameRules.Default with { Movement = default }).IsInitialized);
        Assert.False((GameRules.Default with { Combat = default }).IsInitialized);
        Assert.False((GameRules.Default with { Progression = default }).IsInitialized);

        var withDefaultMovement = new GameRules(
            default,
            GameRules.Default.Combat,
            GameRules.Default.Vitals,
            GameRules.Default.Progression,
            GameRules.Default.Loot,
            GameRules.Default.Shops
        );
        Assert.False(withDefaultMovement.IsInitialized);

        var withValidZeroCosts = new GameRules(
            new MovementRules(1, 1, 1, 1),
            new CombatRules(0, 0, 0, 1000, 0, 1, 0, 1),
            new VitalsRules(0, 0, 0),
            new ProgressionRules(1, 0, 1, 0, 0),
            new LootRules(0),
            new ShopRules(0, 0)
        );
        Assert.True(withValidZeroCosts.IsInitialized);
    }

    /// <summary>The default progression curve fits in a 64-bit integer at level 99.</summary>
    [Fact]
    public void Default_progression_curve_fits_in_long()
    {
        var rules = GameRules.Default.Progression;
        var expected = (long)rules.BaseExperience;

        for (var level = 1; level < rules.MaxLevel; level++)
        {
            expected = expected * (1000L + rules.ExperienceGrowthPerMille) / 1000;
        }

        Assert.Equal(expected, rules.ExperienceToReachMaxLevel);
        Assert.True(rules.ExperienceToReachMaxLevel > rules.BaseExperience);
        Assert.True(rules.ExperienceToReachMaxLevel < long.MaxValue);
    }

    /// <summary>Thresholds keep growing when the growth of one level is less than a point.</summary>
    [Fact]
    public void A_small_curve_is_not_rounded_flat()
    {
        var rules = new ProgressionRules(5, 100, 99, 0, 0);

        Assert.Equal(5, ExperienceCurve.ExperienceForLevel(in rules, 2));
        Assert.Equal(6, ExperienceCurve.ExperienceForLevel(in rules, 3));
        Assert.True(rules.ExperienceToReachMaxLevel > 40_000);
    }

    /// <summary>A curve that already grows keeps dropping the fraction of each level, as saved games expect.</summary>
    [Fact]
    public void A_curve_that_grows_drops_the_fraction_of_each_level()
    {
        var rules = new ProgressionRules(10, 150, 99, 0, 0);

        Assert.Equal(11, ExperienceCurve.ExperienceForLevel(in rules, 2));
        Assert.Equal(12, ExperienceCurve.ExperienceForLevel(in rules, 3));
    }

    /// <summary>ProgressionState rejects a curve that overflows or an unsupported maximum level.</summary>
    [Fact]
    public void Progression_rejects_overflowing_curve_and_unsupported_level()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(1_000_000, 1000, 99, 3, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new ProgressionRules(1, 0, ProgressionRules.MaxSupportedLevel + 1, 0, 0)
        );
    }

    /// <summary>The default attack cooldown is tuned for the 30 Hz authoritative tick.</summary>
    [Fact]
    public void Default_cooldown_matches_thirty_hertz_baseline()
    {
        var rules = GameRules.Default;

        Assert.Equal(23, rules.Combat.AttackCycleTicks);
        Assert.Equal(
            (0, 1, 22, 23),
            (
                rules.Combat.AttackWindUpTicks,
                rules.Combat.AttackHitTicks,
                rules.Combat.AttackRecoveryTicks,
                rules.Combat.AttackCycleTicks
            )
        );
        Assert.True(rules.Movement.WalkUnitsPerTick < rules.Movement.RunUnitsPerTick);
        Assert.True(rules.Movement.RunUnitsPerTick < 2 * 1024);
    }

    /// <summary>MovementState rules reject impossible speeds and cost ratios.</summary>
    [Fact]
    public void Movement_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(0, 64, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 0, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 31, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 64, 0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 64, 3, 0));
    }

    /// <summary>MovementState rules accept equal walk and run speeds and a one-to-one diagonal cost.</summary>
    [Fact]
    public void Movement_rules_accept_boundary_values()
    {
        var rules = new MovementRules(1, 1, 1, 1);

        Assert.Equal(1, rules.WalkUnitsPerTick);
        Assert.Equal(1, rules.DiagonalCostNumerator);
        Assert.Equal(1, rules.DiagonalCostDenominator);
    }

    /// <summary>AttackState rules reject impossible damage and critical values.</summary>
    [Fact]
    public void Combat_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(-1, 1, 50, 1500, 0, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, -1, 50, 1500, 0, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, -1, 1500, 0, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 1001, 1500, 0, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 999, 0, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, -1, 1, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, 0, 0, 9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, 0, 1, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, 0, 1, 9, 0));
    }

    /// <summary>AttackState rules accept the inclusive critical and range boundaries.</summary>
    [Fact]
    public void Combat_rules_accept_boundary_values()
    {
        var alwaysCrit = new CombatRules(0, 0, 1000, 1000, 0, 1, 0, 1);
        var neverCrit = new CombatRules(0, 0, 0, 1000, 0, 1, 0, 1);

        Assert.Equal(1000, alwaysCrit.CriticalChancePerMille);
        Assert.Equal(0, neverCrit.CriticalChancePerMille);
        Assert.Equal(1, neverCrit.AttackCycleTicks);
        Assert.Equal(1, neverCrit.AttackHitTicks);
    }

    /// <summary>Vital rules reject negative regeneration and allow a disabled interval.</summary>
    [Fact]
    public void Vitals_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VitalsRules(-1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VitalsRules(30, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VitalsRules(30, 1, -1));

        var disabled = new VitalsRules(0, 0, 0);
        Assert.Equal(0, disabled.RegenIntervalTicks);
    }

    /// <summary>ProgressionState rules reject impossible experience, level, and party values.</summary>
    [Fact]
    public void Progression_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(0, 1500, 99, 3, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(100, -1, 99, 3, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(100, 1500, 0, 3, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(100, 1500, 99, -1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(100, 1500, 99, 3, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ProgressionRules(100, 1500, 99, 3, 101));

        var boundaries = new ProgressionRules(1, 0, 1, 0, 0);
        Assert.Equal(0, boundaries.PartySharePercent);
        Assert.Equal(0, boundaries.ExperienceGrowthPerMille);
    }

    /// <summary>Loot and shop multipliers must not be negative.</summary>
    [Fact]
    public void Loot_and_shop_rules_reject_negative_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new LootRules(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ShopRules(-1, 500));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ShopRules(1000, -1));

        Assert.Equal(0, new LootRules(0).GlobalChanceMultiplierPerMille);
        Assert.Equal(0, new ShopRules(0, 0).SellMultiplierPerMille);
    }
}
