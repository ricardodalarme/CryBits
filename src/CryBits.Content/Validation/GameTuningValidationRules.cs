using CryBits.Content.Definitions.Combat;
using CryBits.Content.Formulas;
using CryBits.Content.Rules;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for game rule tunables and shared check helper.</summary>
internal static class GameTuningValidationRules
{
    internal static void ValidateTileSizes(ValidationContext context)
    {
        var size = context.Rules.TileSize;
        foreach (var tileset in context.Definitions.Tilesets.Items)
        {
            if (tileset.TileWidth != size || tileset.TileHeight != size)
            {
                context.Warning(
                    ValidationCodes.TilesetTileSize,
                    FormattableString.Invariant(
                        $"The tileset is cut into {tileset.TileWidth}x{tileset.TileHeight} tiles, but the game uses {size}x{size}."
                    ),
                    ValidationSources.Definition("tileset", tileset.Id.Value)
                );
            }
        }
    }

    internal static void ValidateRules(ValidationContext context)
    {
        var rules = context.Rules;

        ValidateMovement(context, rules.Movement);
        ValidateCombat(context, rules.Combat);
        ValidateVitals(context, rules.Vitals);
        ValidateProgression(context, rules.Progression);
        ValidateLoot(context, rules.Loot);
        ValidateShops(context, rules.Shops);
    }

    private static void ValidateMovement(ValidationContext context, MovementRules movement)
    {
        var source = ValidationSources.Rules("movement");

        Check(context, movement.WalkUnitsPerTick > 0, source, "the walk speed must be positive");
        Check(
            context,
            movement.RunUnitsPerTick >= movement.WalkUnitsPerTick,
            source,
            "the run speed must not be below the walk speed"
        );
        Check(
            context,
            movement.WalkUnitsPerTick <= WorldUnits.MaxSpeedPerTick
                && movement.RunUnitsPerTick <= WorldUnits.MaxSpeedPerTick,
            source,
            "the walk and run speeds must not exceed 16 tiles per tick"
        );
        Check(context, movement.DiagonalCostNumerator > 0, source, "the diagonal cost numerator must be positive");
        Check(context, movement.DiagonalCostDenominator > 0, source, "the diagonal cost denominator must be positive");
    }

    private static void ValidateCombat(ValidationContext context, CombatRules combat)
    {
        var source = ValidationSources.Rules("combat");

        Check(context, combat.BaseDamage >= 0, source, "the base damage must not be negative");
        Check(context, combat.DefenseScale >= 0, source, "the defense scale must not be negative");
        Check(
            context,
            combat.CriticalChancePerMille is >= 0 and <= 1000,
            source,
            "the critical chance must be between 0 and 1000 per mille"
        );
        Check(
            context,
            combat.CriticalMultiplierPerMille >= 1000,
            source,
            "the critical multiplier must be at least 1000 per mille"
        );
        Check(
            context,
            combat.AttackWindUpTicks >= 0 && combat.AttackRecoveryTicks >= 0,
            source,
            "the attack wind-up and recovery must not be negative"
        );
        Check(context, combat.AttackHitTicks >= 1, source, "the attack hit must be at least one tick");
        Check(
            context,
            (long)combat.AttackWindUpTicks + combat.AttackHitTicks + combat.AttackRecoveryTicks <= int.MaxValue,
            source,
            "the attack wind-up, hit and recovery must fit in a whole number of ticks"
        );
        Check(context, combat.AttackRangeTiles > 0, source, "the attack range must be positive");
        Check(context, Enum.IsDefined(combat.AttackShape), source, "the attack shape is not defined");
        Check(
            context,
            combat.AttackShape != WeaponShape.Projectile,
            source,
            "the attack shape in the rules must be target, arc, line or circle; only a weapon fires a shot"
        );

        FormulaError? error = null;
        Formula? damage = null;
        var parses = combat.DamageFormula is not { } formula || Formula.TryParse(formula, out damage, out error);
        Check(context, parses, source, $"the damage formula is invalid: {error?.Message}");
        foreach (var name in damage is null ? [] : FormulaNames.UnknownInDamage(damage))
        {
            Check(
                context,
                false,
                source,
                $"the damage formula reads '{name}', which nothing provides. Check the spelling"
            );
        }
    }

    private static void ValidateVitals(ValidationContext context, VitalsRules vitals)
    {
        var source = ValidationSources.Rules("vitals");

        Check(context, vitals.RegenIntervalTicks >= 0, source, "the regeneration interval must not be negative");
        Check(context, vitals.HpPerRegen >= 0, source, "the hit points per regeneration pass must not be negative");
        Check(context, vitals.MpPerRegen >= 0, source, "the magic points per regeneration pass must not be negative");
    }

    private static void ValidateProgression(ValidationContext context, ProgressionRules progression)
    {
        var source = ValidationSources.Rules("progression");

        Check(context, progression.BaseExperience > 0, source, "the base experience must be positive");
        Check(context, progression.ExperienceGrowthPerMille >= 0, source, "the experience growth must not be negative");
        Check(
            context,
            progression.MaxLevel is >= 1 and <= ProgressionRules.MaxSupportedLevel,
            source,
            "the maximum level must be between 1 and the supported maximum"
        );
        Check(context, progression.StatPointsPerLevel >= 0, source, "the stat points per level must not be negative");
        Check(
            context,
            progression.PartySharePercent is >= 0 and <= 100,
            source,
            "the party share percentage must be between 0 and 100"
        );
        Check(
            context,
            progression.LevelDifferenceScalePercent is >= 0 and <= 100,
            source,
            "the level difference scale must be between 0 and 100 percent"
        );
        Check(
            context,
            progression.ExperienceBonusPerMille is >= 0 and <= 100000,
            source,
            "the experience bonus must be between 0 and 100000 per mille"
        );
        Check(
            context,
            progression.PartyBonusPerMemberPerMille is >= 0 and <= 100000,
            source,
            "the party bonus must be between 0 and 100000 per mille"
        );
    }

    private static void ValidateLoot(ValidationContext context, LootRules loot)
    {
        Check(
            context,
            loot.GlobalChanceMultiplierPerMille >= 0,
            ValidationSources.Rules("loot"),
            "the global chance multiplier must not be negative"
        );
    }

    private static void ValidateShops(ValidationContext context, ShopRules shops)
    {
        var source = ValidationSources.Rules("shops");

        Check(context, shops.BuyMultiplierPerMille >= 0, source, "the buy multiplier must not be negative");
        Check(context, shops.SellMultiplierPerMille >= 0, source, "the sell multiplier must not be negative");
    }

    internal static void Check(ValidationContext context, bool condition, string source, string requirement)
    {
        if (!condition)
        {
            context.Error(
                ValidationCodes.InvalidRules,
                FormattableString.Invariant($"Invalid game rule: {requirement}."),
                source
            );
        }
    }

    // Whether a material takes the item, by name or through its category.
}
