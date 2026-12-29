using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Formulas;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for class definitions.</summary>
internal static class ClassValidationRules
{
    internal static void ValidateClass(ValidationContext context, ClassDefinition definition)
    {
        var source = ValidationSources.Definition("class", definition.Id.Value);

        ValidateClassGrowth(context, definition, source);

        foreach (var stack in definition.StartingItems)
        {
            if (stack.Amount <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"A starting item amount must be positive, but the stack of '{stack.Item.Value:D}' carries {stack.Amount}."
                    ),
                    source
                );
                continue;
            }

            if (!context.TryGetItem(stack.Item, out var item))
            {
                continue;
            }

            if (stack.Amount > item.MaxStack)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"The starting stack of '{stack.Item.Value:D}' carries {stack.Amount} but the item max stack is {item.MaxStack}."
                    ),
                    source
                );
            }

            if (item.Kind == ItemKind.Equipment && item.EquipSlot is null && item.EquipSlotId is null)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"The starting equipment item '{stack.Item.Value:D}' does not declare an equipment slot."
                    ),
                    source
                );
            }
        }
    }

    internal static void ValidatePlayableClass(ValidationContext context)
    {
        ClassDefinition? locked = null;
        foreach (var definition in context.Definitions.Classes.All)
        {
            if (!definition.Locked)
            {
                return;
            }

            locked = definition;
        }

        if (locked is not null)
        {
            context.Error(
                ValidationCodes.InvalidClassGrowth,
                "Every class is locked, so no character can be created. Unlock at least one class.",
                ValidationSources.Definition("class", locked.Id.Value)
            );
        }
    }

    private static void ValidateClassGrowth(ValidationContext context, ClassDefinition definition, string source)
    {
        void Fail(string message) => context.Error(ValidationCodes.InvalidClassGrowth, message, source);

        var maxLevel = context.Rules.Progression.MaxLevel;
        if (definition.RequiredLevel < 0 || definition.RequiredLevel > maxLevel)
        {
            Fail(FormattableString.Invariant($"The field 'requiredLevel' must be between 0 and {maxLevel}."));
        }

        if (definition.StatPointsPerLevel < 0)
        {
            Fail("The field 'statPointsPerLevel' must not be negative.");
        }

        var previous = 0L;
        for (var index = 0; index < definition.ExperienceTable.Length; index++)
        {
            if (definition.ExperienceTable[index] <= previous)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The experience table must grow: level {index + 2} needs more than {previous} experience."
                    )
                );
                break;
            }

            previous = definition.ExperienceTable[index];
        }

        if (!string.IsNullOrWhiteSpace(definition.ExperienceFormula))
        {
            if (!Formula.TryParse(definition.ExperienceFormula, out var formula, out var error))
            {
                Fail(FormattableString.Invariant($"The experience formula is invalid: {error?.Message}"));
            }
            else if (formula.Identifiers.FirstOrDefault(static name => name is not ("level" or "base")) is { } unknown)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The experience formula reads '{unknown}'. Only 'level' and 'base' are available."
                    )
                );
            }
        }

        var levels = new HashSet<int>();
        foreach (var reward in definition.LevelRewards)
        {
            if (reward.Level < 2 || reward.Level > maxLevel)
            {
                Fail(
                    FormattableString.Invariant(
                        $"A level reward must be for a level from 2 to {maxLevel}, not {reward.Level}."
                    )
                );
            }
            else if (!levels.Add(reward.Level))
            {
                Fail(FormattableString.Invariant($"Level {reward.Level} has two rewards. Join them into one."));
            }

            if (reward.StatPoints < 0)
            {
                Fail(
                    FormattableString.Invariant($"The reward of level {reward.Level} must not take stat points away.")
                );
            }
        }
    }
}
