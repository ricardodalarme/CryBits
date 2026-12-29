using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;

namespace CryBits.Content.Tests.Rules;

/// <summary>Verifies the per-part fallback of attack timings from a weapon to the game rules.</summary>
public sealed class AttackTimingTests
{
    private static readonly CombatRules Rules = new(10, 1, 0, 1000, 5, 2, 13, 1);

    /// <summary>Bare hands and a plain weapon use every part of the game rule.</summary>
    [Fact]
    public void No_weapon_uses_the_game_rule_for_every_part()
    {
        var timing = AttackTiming.For(null, Rules);

        Assert.Equal(new AttackTiming(5, 2, 13), timing);
        Assert.Equal(20, timing.CycleTicks);
    }

    /// <summary>A zero part on a weapon falls back to the rule while set parts override it.</summary>
    [Fact]
    public void A_weapon_overrides_only_the_parts_it_sets()
    {
        Assert.Equal(new AttackTiming(5, 2, 13), AttackTiming.For(new WeaponProfile(), Rules));

        var timing = AttackTiming.For(
            new WeaponProfile
            {
                WindUpTicks = 1,
                HitTicks = 3,
                RecoveryTicks = 4,
            },
            Rules
        );

        Assert.Equal(new AttackTiming(1, 3, 4), timing);
        Assert.Equal(8, timing.CycleTicks);
    }

    /// <summary>The cycle adds the three parts and never wraps past a whole number.</summary>
    [Fact]
    public void The_cycle_adds_the_parts()
    {
        Assert.Equal(int.MaxValue, new AttackTiming(int.MaxValue, 1, 1).CycleTicks);
        Assert.Equal(3, new AttackTiming(0, 1, 2).CycleTicks);
    }
}
