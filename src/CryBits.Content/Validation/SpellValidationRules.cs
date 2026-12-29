using CryBits.Content.Definitions.Spells;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for spell definitions.</summary>
internal static class SpellValidationRules
{
    internal static void ValidateSpells(ValidationContext context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spell in context.Definitions.Spells.All)
        {
            var source = ValidationSources.Definition("spell", spell.Id.Value);
            void Refuse(string message) =>
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Spell '{spell.Key}' {message}"),
                    source
                );

            if (!seen.Add(spell.Key))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Another spell already uses the key '{spell.Key}'. Choose a unique key."
                    ),
                    source
                );
            }

            if (
                spell.RangeTiles is < 0 or > SpellDefinition.MaxTiles
                || spell.RadiusTiles is < 0 or > SpellDefinition.MaxTiles
            )
            {
                Refuse(FormattableString.Invariant($"range and radius must be 0 to {SpellDefinition.MaxTiles} tiles."));
            }

            if (
                spell.ManaCost < 0
                || spell.HealthCost < 0
                || spell.CostItemCount < 0
                || spell.CastTicks < 0
                || spell.CooldownTicks < 0
                || spell.MaxTargets < 0
                || spell.LearnAtLevel < 0
                || spell.ProjectileSpeed < 0
                || spell.ProjectilePierce < 0
            )
            {
                Refuse("has a number below zero.");
            }

            if (spell.ProjectileSpeed > 0 && spell.Target is not (SpellTarget.Enemy or SpellTarget.Direction))
            {
                Refuse("can throw a projectile only at an enemy or in a direction.");
            }

            if (spell.ProjectileHoming && (spell.Target != SpellTarget.Enemy || spell.ProjectileSpeed == 0))
            {
                Refuse("can follow a target only as a projectile aimed at an enemy.");
            }

            if (spell.Area is not null)
            {
                if (!spell.Effects.IsDefaultOrEmpty)
                {
                    Refuse("leaves an area, so put its effects on the area and leave the spell effects empty.");
                }

                if (spell.ProjectileSpeed > 0)
                {
                    Refuse("cannot both fly as a projectile and leave an area.");
                }

                if (spell.RadiusTiles > 0)
                {
                    Refuse("leaves an area, so set the size on the area and leave radiusTiles at zero.");
                }
            }

            if (spell.CostItem is { } item)
            {
                EffectRules.ValidateItemReference(context, item, source, "cost");
                if (spell.CostItemCount == 0)
                {
                    Refuse("names a cost item, so costItemCount must be above zero.");
                }
            }

            foreach (var classId in spell.Classes)
            {
                if (!context.Definitions.Classes.TryGet(classId, out _))
                {
                    Refuse(FormattableString.Invariant($"names the class '{classId.Value:D}', which does not exist."));
                }
            }

            EffectRules.ValidateEffectList(context, spell.Effects, source, "effects", allowSummon: true);
            EffectRules.ValidateEffectList(context, spell.CasterEffects, source, "casterEffects", allowSummon: true);
            ConditionRules.Validate(context, spell.Conditions, source, "conditions");
        }
    }
}
