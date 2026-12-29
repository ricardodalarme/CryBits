using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Rules;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for NPC definitions.</summary>
internal static class NpcValidationRules
{
    internal static void ValidateNpc(ValidationContext context, NpcDefinition definition)
    {
        var source = ValidationSources.Definition("npc", definition.Id.Value);

        if (definition.Weapon is { } weapon)
        {
            ItemValidationRules.CheckWeapon(context, weapon, source);
        }

        foreach (var enemy in definition.Enemies)
        {
            if (!context.Definitions.Npcs.All.ToArray().Any(other => other.Faction == enemy))
            {
                context.Warning(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"No NPC belongs to the faction '{enemy}' it attacks."),
                    source
                );
            }
        }

        GameTuningValidationRules.Check(
            context,
            definition.LeashTiles >= 0,
            source,
            "the distance to give up after must not be negative"
        );
        GameTuningValidationRules.Check(
            context,
            definition.RareChancePerMille is >= 0 and <= 1000,
            source,
            "the rare chance must be 0 to 1000 per mille"
        );
        GameTuningValidationRules.Check(
            context,
            definition.Rules.Length <= BehaviorRule.MaxRules,
            source,
            "an NPC holds at most 12 behaviour rules"
        );
        foreach (var rule in definition.Rules)
        {
            GameTuningValidationRules.Check(
                context,
                Enum.IsDefined(rule.When) && Enum.IsDefined(rule.Do),
                source,
                "a behaviour rule is of an unknown kind"
            );
            GameTuningValidationRules.Check(
                context,
                rule.Value >= 0 && rule.Amount >= 0 && rule.CooldownSeconds >= 0,
                source,
                "a behaviour rule number must not be negative"
            );
            GameTuningValidationRules.Check(
                context,
                rule.Do is not (BehaviorDo.CastSpell or BehaviorDo.HealAlly) || rule.Spell is not null,
                source,
                "a behaviour rule that casts needs a spell"
            );
            GameTuningValidationRules.Check(
                context,
                rule.Do != BehaviorDo.Summon
                    || (rule.Npc is not null && rule.Amount is >= 1 and <= BehaviorRule.MaxSummons),
                source,
                "a behaviour rule that summons needs a helper and an amount of 1 to 8"
            );
            GameTuningValidationRules.Check(
                context,
                rule.Do != BehaviorDo.Say || !rule.Text.IsEmpty,
                source,
                "a behaviour rule that speaks needs a text"
            );
        }

        var known = new Dictionary<ContentId<LootTableDefinition>, LootValidationRules.LootUse>();
        long stacks = definition.Drops.Length;
        long steps = 0;
        foreach (var id in definition.LootTables)
        {
            if (context.Definitions.LootTables.TryGet(id, out var table))
            {
                var use = LootValidationRules.WorstUse(context, table, known);
                stacks = LootValidationRules.Cap(stacks + use.Stacks);
                steps = LootValidationRules.Cap(steps + use.Steps);
            }
        }

        if (stacks > LootRoller.MaxStacks || steps > LootRoller.MaxSteps)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant(
                    $"One defeat can make {steps} picks and give {stacks} stacks; the limits are {LootRoller.MaxSteps} and {LootRoller.MaxStacks}."
                ),
                source
            );
        }

        foreach (var drop in definition.Drops)
        {
            if (drop.ChancePerMille is < 0 or > 1000)
            {
                context.Error(
                    ValidationCodes.InvalidLootChance,
                    FormattableString.Invariant(
                        $"The loot chance must be between 0 and 1000 per mille, but it is {drop.ChancePerMille}."
                    ),
                    source
                );
            }

            if (drop.MinAmount <= 0 || drop.MinAmount > drop.MaxAmount)
            {
                context.Error(
                    ValidationCodes.InvalidLootRange,
                    FormattableString.Invariant(
                        $"The loot amount range {drop.MinAmount}..{drop.MaxAmount} must be positive and non-empty."
                    ),
                    source
                );
            }
        }
    }
}
