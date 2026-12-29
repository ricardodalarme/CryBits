using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Rules;
using CryBits.Content.Validation;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies that attack wind-up, hit and recovery values are checked when content is validated.</summary>
public sealed class AttackTimingValidationTests
{
    /// <summary>A weapon with a negative timing part is reported.</summary>
    [Fact]
    public void A_weapon_with_negative_timing_is_reported()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Kind = ItemKind.Equipment,
            Stackable = false,
            MaxStack = 1,
            EquipSlot = EquipmentSlot.Weapon,
            Weapon = new WeaponProfile { RecoveryTicks = -1 },
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("attack wind-up, hit, recovery", StringComparison.Ordinal)
        );
    }

    /// <summary>A rule set whose three timing parts overflow a whole number of ticks is reported.</summary>
    [Fact]
    public void Rules_whose_attack_cycle_overflows_are_reported()
    {
        var rules = GameRules.Default with { Combat = new CombatRules(10, 1, 0, 1500, int.MaxValue, 1, 1, 1) };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(rules: rules));

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("fit in a whole number", StringComparison.Ordinal)
        );
    }

    /// <summary>The rules cannot turn an unarmed swing into a shot, which needs a weapon.</summary>
    [Fact]
    public void Rules_whose_attack_shape_is_a_projectile_are_reported()
    {
        var rules = GameRules.Default with
        {
            Combat = GameRules.Default.Combat with { AttackShape = WeaponShape.Projectile },
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(rules: rules));

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("only a weapon fires a shot", StringComparison.Ordinal)
        );
    }
}
