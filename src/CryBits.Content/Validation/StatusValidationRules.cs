using CryBits.Content.Definitions.Statuses;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for status definitions.</summary>
internal static class StatusValidationRules
{
    internal static void ValidateStatuses(ValidationContext context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var status in context.Definitions.Statuses.All)
        {
            var source = ValidationSources.Definition("status", status.Id.Value);
            if (!seen.Add(status.Key))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Another status already uses the key '{status.Key}'. Choose a unique key."
                    ),
                    source
                );
            }

            if (status.DurationTicks < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' durationTicks must be 0 or greater."),
                    source
                );
            }

            if (status.MaxStacks is < 1 or > StatusDefinition.MaxAllowedStacks)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Status '{status.Key}' maxStacks must be between 1 and {StatusDefinition.MaxAllowedStacks}."
                    ),
                    source
                );
            }

            if (status.MaxDurationTicks < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' maxDurationTicks must be 0 or greater."),
                    source
                );
            }

            if (
                status.ShieldAmount < 0
                || status.PeriodicIntervalTicks < 0
                || status.PeriodicDamage < 0
                || status.PeriodicHeal < 0
                || status.LightRadiusTiles is < 0 or > 16
                || status.ResistPerPointPerMille is < 0 or > 750
            )
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' has an out-of-range numeric field."),
                    source
                );
            }

            EffectRules.ValidateEffectList(context, status.OnStartEffects, source, "onStartEffects");
            EffectRules.ValidateEffectList(context, status.OnEndEffects, source, "onEndEffects");
            EffectRules.ValidateEffectList(context, status.OnMaxStackEffects, source, "onMaxStackEffects");
            EffectRules.ValidateEffectList(context, status.OnHitEffects, source, "onHitEffects");
            EffectRules.ValidateEffectList(context, status.WhenHitEffects, source, "whenHitEffects");
        }
    }
}
