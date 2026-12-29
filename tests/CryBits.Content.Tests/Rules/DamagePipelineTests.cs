using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;

namespace CryBits.Content.Tests.Rules;

/// <summary>Proves the integer-only DamagePipeline steps, toggles, resistances, and shields.</summary>
public sealed class DamagePipelineTests
{
    /// <summary>Changing one combat number keeps the others, and a value out of range is refused.</summary>
    [Fact]
    public void Changing_one_combat_setting_keeps_the_rest()
    {
        var rules = DefaultCombat with { EnableDodge = true, BlockChancePerMille = 250 };

        var changed = rules with { BaseDamage = 40 };

        Assert.True(changed.EnableDodge);
        Assert.Equal(250, changed.BlockChancePerMille);
        Assert.Equal(40, changed.BaseDamage);
        Assert.Throws<ArgumentOutOfRangeException>(() => rules with { BlockChancePerMille = 1001 });
        Assert.Throws<ArgumentOutOfRangeException>(() => rules with { MinimumDamage = -1 });
    }

    private static CombatRules DefaultCombat => new(10, 500, 0, 1500, 0, 1, 9, 2);

    /// <summary>Turning dodge off guarantees a hit cannot be dodged even with high agility.</summary>
    [Fact]
    public void Dodge_can_be_toggled_on_and_off()
    {
        var input = new DamageInput
        {
            BaseAmount = 20,
            AttackStat = 10,
            DefenseStat = 4,
            TargetAgility = 50,
        };

        var offRules = DefaultCombat with { EnableDodge = false };
        var offResult = DamagePipeline.Resolve(in input, in offRules, _ => true, _ => 0, recordSteps: true);
        Assert.Equal(HitOutcome.Normal, offResult.Outcome);
        Assert.Contains(offResult.Steps, s =>
            s.Step == "Dodge" && s.Summary.Contains("Turned off", StringComparison.Ordinal)
        );

        var onRules = DefaultCombat with { EnableDodge = true, DodgePerAgilityPerMille = 10 };
        var onResult = DamagePipeline.Resolve(in input, in onRules, _ => true, _ => 0, recordSteps: true);
        Assert.Equal(HitOutcome.Dodge, onResult.Outcome);
        Assert.Equal(0, onResult.FinalDamage);
    }

    /// <summary>Pure damage ignores defence, back attack adds bonus, shield absorbs before HP, and steps are recorded.</summary>
    [Fact]
    public void Pure_damage_back_attack_and_shield_produce_step_by_step_log()
    {
        var rules = DefaultCombat with { BackAttackBonusPerMille = 250, LevelDifferenceScalePerMille = 50 };

        var input = new DamageInput
        {
            BaseAmount = 20,
            AttackStat = 20,
            DefenseStat = 100,
            Category = DamageCategory.Pure,
            IsBackAttack = true,
            AttackerLevel = 5,
            TargetLevel = 3,
            ShieldAvailable = 15,
        };

        // Pure: 20 + 20 = 40 -> Back attack +25% = 50 -> Level diff (+10%) = 55 -> Shield absorbs 15 -> 40 HP damage.
        var result = DamagePipeline.Resolve(in input, in rules, _ => false, _ => 0, recordSteps: true);
        Assert.Equal(HitOutcome.Normal, result.Outcome);
        Assert.Equal(15, result.ShieldAbsorbed);
        Assert.Equal(40, result.FinalDamage);
        Assert.True(result.Steps.Length >= 5);
    }

    /// <summary>Negative resistance below -1000 heals, 1000 is immune, and full shield absorption reports Absorbed.</summary>
    [Fact]
    public void Immune_heal_and_full_shield_absorb_outcomes_are_distinct()
    {
        var rules = DefaultCombat;

        var immuneInput = new DamageInput { BaseAmount = 20, ResistancePerMille = 1000 };
        var immune = DamagePipeline.Resolve(in immuneInput, in rules, _ => false, _ => 0);
        Assert.Equal(HitOutcome.Immune, immune.Outcome);
        Assert.Equal(0, immune.FinalDamage);

        var healInput = new DamageInput { BaseAmount = 20, ResistancePerMille = -2000 };
        var heal = DamagePipeline.Resolve(in healInput, in rules, _ => false, _ => 0);
        Assert.Equal(HitOutcome.Heal, heal.Outcome);
        Assert.Equal(20, heal.Healing);

        var shieldInput = new DamageInput { BaseAmount = 20, ShieldAvailable = 50 };
        var absorbed = DamagePipeline.Resolve(in shieldInput, in rules, _ => false, _ => 0);
        Assert.Equal(HitOutcome.Absorbed, absorbed.Outcome);
        Assert.Equal(0, absorbed.FinalDamage);
        Assert.Equal(20, absorbed.ShieldAbsorbed);
    }

    [Fact]
    public void A_hit_soaked_to_nothing_is_not_immunity()
    {
        var rules = DefaultCombat with { MinimumDamage = 0 };
        var input = new DamageInput { BaseAmount = 1, DefenseStat = 100 };

        var result = DamagePipeline.Resolve(in input, in rules, _ => false, _ => 0);

        Assert.Equal((HitOutcome.Normal, 0), (result.Outcome, result.FinalDamage));
    }

    [Fact]
    public void A_side_without_a_level_skips_the_level_difference()
    {
        var rules = DefaultCombat with { LevelDifferenceScalePerMille = 100 };
        var input = new DamageInput
        {
            BaseAmount = 20,
            AttackerLevel = 9,
            TargetLevel = 0,
            UsePrecomputedBase = true,
        };

        var result = DamagePipeline.Resolve(in input, in rules, _ => false, _ => 0);

        Assert.Equal(20, result.FinalDamage);
    }
}
