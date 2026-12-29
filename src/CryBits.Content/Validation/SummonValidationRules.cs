using CryBits.Content.Definitions.Npcs;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for summon definitions.</summary>
internal static class SummonValidationRules
{
    internal static void ValidateSummons(ValidationContext context)
    {
        foreach (var summon in context.Definitions.Get<SummonDefinition>().All)
        {
            var source = ValidationSources.Definition("summon", summon.Id.Value);
            void Fail(string message) =>
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Summon '{summon.Id.Value:D}' {message}"),
                    source
                );

            if (summon.Npc.IsEmpty || !context.Definitions.Npcs.TryGet(summon.Npc, out var npc))
            {
                context.Error(
                    ValidationCodes.MissingNpc,
                    FormattableString.Invariant(
                        $"Summon '{summon.Id.Value:D}' needs an npc: choose the NPC template it looks like and attacks with."
                    ),
                    source
                );
            }
            else if (npc.Unattackable)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"Summon '{summon.Id.Value:D}' uses the unattackable NPC '{npc.Id.Value:D}'; choose an attackable NPC so enemies can fight the summon."
                    ),
                    source
                );
            }

            if (summon.DurationTicks is < 1 or > SummonDefinition.MaxDurationTicks)
            {
                Fail(
                    FormattableString.Invariant(
                        $"durationTicks must be 1 to {SummonDefinition.MaxDurationTicks} (30 ticks = 1 second)."
                    )
                );
            }

            if (summon.MaxPerOwner is < 1 or > SummonDefinition.MaxPerOwnerLimit)
            {
                Fail(FormattableString.Invariant($"maxPerOwner must be 1 to {SummonDefinition.MaxPerOwnerLimit}."));
            }

            if (!Enum.IsDefined(summon.Order))
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    FormattableString.Invariant($"Summon '{summon.Id.Value:D}' has an unknown order."),
                    source
                );
            }
        }
    }
}
