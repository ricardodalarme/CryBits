using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Rules;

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

        ValidateDrops(context, definition, source);
    }

    private static void ValidateDrops(ValidationContext context, NpcDefinition definition, string source)
    {
        long stacks = 0;
        for (var index = 0; index < definition.Drops.Length; index++)
        {
            var drop = definition.Drops[index];
            var at = FormattableString.Invariant($"drops[{index}]");
            ConditionRules.Validate(context, drop.Conditions, source, at + ".conditions");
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

            GameTuningValidationRules.Check(
                context,
                drop.Item is null != drop.OneOf.IsEmpty,
                source,
                "a drop gives an item or a list to pick from, and not both"
            );
            if (drop.OneOf.IsEmpty)
            {
                ValidateAmount(context, drop.MinAmount, drop.MaxAmount, source);
                stacks++;
                continue;
            }

            GameTuningValidationRules.Check(
                context,
                drop.Picks <= LootEntry.MaxPicks && drop.OneOf.Length <= LootEntry.MaxChoices,
                source,
                "a drop makes at most 20 picks from at most 100 choices"
            );
            for (var choiceIndex = 0; choiceIndex < drop.OneOf.Length; choiceIndex++)
            {
                var choice = drop.OneOf[choiceIndex];
                ConditionRules.Validate(
                    context,
                    choice.Conditions,
                    source,
                    FormattableString.Invariant($"{at}.oneOf[{choiceIndex}].conditions")
                );
                GameTuningValidationRules.Check(context, choice.Weight > 0, source, "a loot weight must be positive");
                if (choice.Item is not null)
                {
                    ValidateAmount(context, choice.MinAmount, choice.MaxAmount, source);
                }
            }

            stacks += drop.NoRepeats
                ? Math.Min(drop.Picks, drop.OneOf.Count(static choice => choice.Item is not null))
                : drop.Picks;
        }

        GameTuningValidationRules.Check(
            context,
            stacks <= LootRoller.MaxStacks,
            source,
            "one defeat can give at most 50 stacks"
        );
    }

    private static void ValidateAmount(ValidationContext context, int minimum, int maximum, string source)
    {
        if (minimum <= 0 || minimum > maximum)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant(
                    $"The loot amount range {minimum}..{maximum} must be positive and non-empty."
                ),
                source
            );
        }
    }
}
