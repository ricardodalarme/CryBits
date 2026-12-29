using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for area definitions.</summary>
internal static class AreaValidationRules
{
    internal static void ValidateAreas(ValidationContext context)
    {
        foreach (var area in context.Definitions.Get<AreaDefinition>().All)
        {
            var source = ValidationSources.Definition("area", area.Id.Value);
            void Fail(string message) =>
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Area '{area.Id.Value:D}' {message}"),
                    source
                );

            if (!Enum.IsDefined(area.Shape))
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    FormattableString.Invariant($"Area '{area.Id.Value:D}' has an unknown shape."),
                    source
                );
            }

            if (
                area.RadiusTiles is < 1 or > AreaDefinition.MaxTiles
                || area.LengthTiles is < 1 or > AreaDefinition.MaxTiles
                || area.WidthTiles is < 1 or > AreaDefinition.MaxTiles
                || area.HeightTiles is < 1 or > AreaDefinition.MaxTiles
            )
            {
                Fail(FormattableString.Invariant($"sizes must be 1 to {AreaDefinition.MaxTiles} tiles."));
            }

            if (
                area.WarningTicks < 0
                || area.WarningTicks > AreaDefinition.MaxTicks
                || area.PulseIntervalTicks < 0
                || area.PulseIntervalTicks > AreaDefinition.MaxTicks
                || area.Pulses is < 0 or > AreaDefinition.MaxPulses
                || area.GrowPerPulseTiles is < 0 or > AreaDefinition.MaxTiles
                || area.MovePerPulseTiles is < 0 or > AreaDefinition.MaxTiles
            )
            {
                Fail("has a timing, growth or movement value outside its allowed range.");
            }

            if ((area.Pulses == 0 || area.Pulses > 1) && area.PulseIntervalTicks < 1)
            {
                Fail("needs a pulse interval of at least one tick when it pulses more than once or never stops.");
            }

            if (area.FollowCaster && area.MovePerPulseTiles > 0)
            {
                Fail("cannot both follow its caster and move on its own.");
            }

            if (!Enum.IsDefined(area.Targets))
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    FormattableString.Invariant($"Area '{area.Id.Value:D}' has an unknown target side."),
                    source
                );
            }

            ValidateAreaEffects(context, area.EnterEffects, source, "enterEffects");
            ValidateAreaEffects(context, area.StayEffects, source, "stayEffects");
            ValidateAreaEffects(context, area.LeaveEffects, source, "leaveEffects");
        }
    }

    private static void ValidateAreaEffects(
        ValidationContext context,
        System.Collections.Immutable.ImmutableArray<Effect> effects,
        string source,
        string field
    )
    {
        EffectRules.ValidateEffectList(context, effects, source, field);
        for (var index = 0; index < effects.Length; index++)
        {
            if (effects[index].Target != EffectTarget.Target)
            {
                context.Error(
                    ValidationCodes.InvalidEffect,
                    FormattableString.Invariant(
                        $"The field '{field}[{index}].target' must stay Target, because the area chooses the target."
                    ),
                    source
                );
            }
        }
    }
}
