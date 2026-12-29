using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;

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

            if (area.IsTrap)
            {
                if (area.MaxPerOwner is < 1 or > 32)
                {
                    Fail("must allow 1 to 32 traps per owner.");
                }

                if (area.Targets != AreaTargets.Enemies)
                {
                    Fail("is a trap, so its targets must stay Enemies: traps are set off by enemies.");
                }

                if (!area.StayEffects.IsDefaultOrEmpty || !area.LeaveEffects.IsDefaultOrEmpty)
                {
                    Fail(
                        "is a trap, so stayEffects and leaveEffects are ignored; put what the trap does in enterEffects."
                    );
                }

                if (area.GrowPerPulseTiles != 0 || area.MovePerPulseTiles != 0 || area.FollowCaster)
                {
                    Fail(
                        "is a trap, so it must stay where it is placed: growPerPulseTiles and movePerPulseTiles must be 0 and followCaster off."
                    );
                }

                if (area.EnterEffects.IsDefaultOrEmpty)
                {
                    Fail("is a trap with no enterEffects; add at least one effect so triggering it does something.");
                }

                if (area.DetectionRadiusTiles is < 1 or > AreaDefinition.MaxTiles)
                {
                    Fail(
                        FormattableString.Invariant(
                            $"detectionRadiusTiles must be 1 to {AreaDefinition.MaxTiles} tiles."
                        )
                    );
                }

                if (
                    area.DetectionStatusKey.Length > 0
                    && !context.Definitions.Statuses.Items.Any(status =>
                        string.Equals(status.Key, area.DetectionStatusKey, StringComparison.Ordinal)
                    )
                )
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"Area '{area.Id.Value:D}' detectionStatusKey names the status '{area.DetectionStatusKey}', which does not exist."
                        ),
                        source
                    );
                }

                if (area.PerceptionDifficulty > 0)
                {
                    if (string.IsNullOrWhiteSpace(area.PerceptionStatKey))
                    {
                        Fail("needs a perceptionStatKey when perceptionDifficulty is above zero.");
                    }
                    else if (
                        !BuiltInStats.IsBuiltIn(area.PerceptionStatKey)
                        && !context.Definitions.Stats.Items.Any(stat =>
                            string.Equals(stat.Key, area.PerceptionStatKey, StringComparison.Ordinal)
                        )
                    )
                    {
                        context.Error(
                            ValidationCodes.InvalidDefinition,
                            FormattableString.Invariant(
                                $"Area '{area.Id.Value:D}' perceptionStatKey names the stat '{area.PerceptionStatKey}', which does not exist."
                            ),
                            source
                        );
                    }
                }

                if (string.IsNullOrWhiteSpace(area.DetectionStatusKey) && area.PerceptionDifficulty <= 0)
                {
                    Fail(
                        "is a trap with no way to be detected: set detectionStatusKey or a positive perceptionDifficulty."
                    );
                }
            }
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
