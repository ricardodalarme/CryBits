using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for item definitions.</summary>
internal static class ItemValidationRules
{
    internal static void ValidateItem(ValidationContext context, ItemDefinition definition)
    {
        var source = ValidationSources.Definition("item", definition.Id.Value);

        if (definition.MaxStack < 1)
        {
            context.Error(
                ValidationCodes.InvalidMaxStack,
                FormattableString.Invariant($"The item max stack must be at least 1, but it is {definition.MaxStack}."),
                source
            );
            return;
        }

        if (definition.Stackable && definition.MaxStack <= 1)
        {
            context.Error(
                ValidationCodes.InvalidMaxStack,
                "A stackable item must have a max stack greater than 1.",
                source
            );
        }

        if (definition.Weapon is not { } weapon)
        {
            return;
        }

        GameTuningValidationRules.Check(
            context,
            definition.EquipSlot == EquipmentSlot.Weapon,
            source,
            "only an item worn in the weapon slot may set how it attacks"
        );
        CheckWeapon(context, weapon, source);
    }

    internal static void CheckWeapon(ValidationContext context, WeaponProfile weapon, string source)
    {
        GameTuningValidationRules.Check(
            context,
            Enum.IsDefined(weapon.Shape),
            source,
            "the weapon shape is not defined"
        );
        GameTuningValidationRules.Check(
            context,
            weapon.RangeTiles is >= 1 and <= WeaponProfile.MaxTiles,
            source,
            "the weapon reach must be 1 to 32 tiles"
        );
        GameTuningValidationRules.Check(
            context,
            weapon.WindUpTicks >= 0 && weapon.HitTicks >= 0 && weapon.RecoveryTicks >= 0 && weapon.MaxTargets >= 0,
            source,
            "the attack wind-up, hit, recovery and most targets must not be negative"
        );
        GameTuningValidationRules.Check(
            context,
            (long)weapon.WindUpTicks + weapon.HitTicks + weapon.RecoveryTicks <= int.MaxValue,
            source,
            "the attack wind-up, hit and recovery must fit in a whole number of ticks"
        );
        GameTuningValidationRules.Check(
            context,
            weapon.DamagePercent is >= 1 and <= 1000,
            source,
            "the weapon damage must be 1 to 1000 percent"
        );
        GameTuningValidationRules.Check(
            context,
            weapon.Shape == WeaponShape.Projectile ? weapon.ProjectileSpeed > 0 : weapon.ProjectileSpeed == 0,
            source,
            "a projectile weapon needs a projectile speed, and other shapes must leave it at zero"
        );
    }
}
