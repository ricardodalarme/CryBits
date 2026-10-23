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

        Assert.Equal(32, rules.Movement.WalkUnitsPerTick);
        Assert.Equal(64, rules.Movement.RunUnitsPerTick);
        Assert.Equal(3, rules.Movement.DiagonalCostNumerator);
        Assert.Equal(2, rules.Movement.DiagonalCostDenominator);

        Assert.Equal(10, rules.Combat.BaseDamage);
        Assert.Equal(1, rules.Combat.DefenseScale);
        Assert.Equal(50, rules.Combat.CriticalChancePerMille);
        Assert.Equal(1500, rules.Combat.CriticalMultiplierPerMille);
        Assert.Equal(10, rules.Combat.AttackCooldownTicks);
        Assert.Equal(1, rules.Combat.AttackRangeTiles);

        Assert.Equal(30, rules.Vitals.RegenIntervalTicks);
        Assert.Equal(1, rules.Vitals.HpPerRegen);
        Assert.Equal(1, rules.Vitals.MpPerRegen);

        Assert.Equal(100, rules.Progression.BaseExperience);
        Assert.Equal(1500, rules.Progression.ExperienceGrowthPerMille);
        Assert.Equal(99, rules.Progression.MaxLevel);
        Assert.Equal(3, rules.Progression.StatPointsPerLevel);
        Assert.Equal(100, rules.Progression.PartySharePercent);

        Assert.Equal(1000, rules.Loot.GlobalChanceMultiplierPerMille);
        Assert.Equal(1000, rules.Shops.BuyMultiplierPerMille);
        Assert.Equal(500, rules.Shops.SellMultiplierPerMille);
    }

    /// <summary>Movement rules reject impossible speeds and cost ratios.</summary>
    [Fact]
    public void Movement_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(0, 64, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 0, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 31, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 64, 0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MovementRules(32, 64, 3, 0));
    }

    /// <summary>Movement rules accept equal walk and run speeds and a one-to-one diagonal cost.</summary>
    [Fact]
    public void Movement_rules_accept_boundary_values()
    {
        var rules = new MovementRules(1, 1, 1, 1);

        Assert.Equal(1, rules.WalkUnitsPerTick);
        Assert.Equal(1, rules.DiagonalCostNumerator);
        Assert.Equal(1, rules.DiagonalCostDenominator);
    }

    /// <summary>Combat rules reject impossible damage and critical values.</summary>
    [Fact]
    public void Combat_rules_reject_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(-1, 1, 50, 1500, 10, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, -1, 50, 1500, 10, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, -1, 1500, 10, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 1001, 1500, 10, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 999, 10, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CombatRules(10, 1, 50, 1500, 10, 0));
    }

    /// <summary>Combat rules accept the inclusive critical and range boundaries.</summary>
    [Fact]
    public void Combat_rules_accept_boundary_values()
    {
        var alwaysCrit = new CombatRules(0, 0, 1000, 1000, 0, 1);
        var neverCrit = new CombatRules(0, 0, 0, 1000, 0, 1);

        Assert.Equal(1000, alwaysCrit.CriticalChancePerMille);
        Assert.Equal(0, neverCrit.CriticalChancePerMille);
        Assert.Equal(0, neverCrit.AttackCooldownTicks);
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

    /// <summary>Progression rules reject impossible experience, level, and party values.</summary>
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
