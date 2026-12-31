using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Formulas;

namespace CryBits.Content.Validation;

/// <summary>Checks every condition list: the things it names exist and its formulas can be read.</summary>
internal static class ConditionRules
{
    /// <summary>Checks one list and everything nested in it.</summary>
    /// <param name="context">The validation context.</param>
    /// <param name="conditions">The conditions.</param>
    /// <param name="source">The definition they belong to.</param>
    /// <param name="field">The path of the list inside the definition.</param>
    internal static void Validate(
        ValidationContext context,
        ImmutableArray<Condition> conditions,
        string source,
        string field
    ) => Validate(context, conditions, source, field, depth: 0, groups: "");

    private static void Validate(
        ValidationContext context,
        ImmutableArray<Condition> conditions,
        string source,
        string field,
        int depth,
        string groups
    )
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return;
        }

        if (conditions.Length > ConditionLimits.MaxConditionsPerList)
        {
            context.Error(
                ValidationCodes.InvalidCondition,
                FormattableString.Invariant(
                    $"The list at '{field}' holds more than {ConditionLimits.MaxConditionsPerList} conditions."
                ),
                source
            );
        }

        for (var index = 0; index < conditions.Length; index++)
        {
            var at = FormattableString.Invariant($"{field}[{index}]");
            Validate(context, conditions[index], source, at, depth, groups);
        }
    }

    // The path says where a condition is; the groups say what an author sees around it.
    private static void Validate(
        ValidationContext context,
        Condition condition,
        string source,
        string field,
        int depth,
        string groups
    )
    {
        void Error(string problem) =>
            context.Error(
                ValidationCodes.InvalidCondition,
                FormattableString.Invariant(
                    $"The condition at '{field}'{(groups.Length == 0 ? "" : $" (in {groups})")} {problem}"
                ),
                source
            );

        if (depth > ConditionLimits.MaxDepth)
        {
            Error(FormattableString.Invariant($"is nested more than {ConditionLimits.MaxDepth} deep."));
            return;
        }

        foreach (var problem in ModuleReferences.ProblemsOf(condition))
        {
            Error(problem);
        }

        switch (condition)
        {
            case ClassCondition value when !context.TryGetClass(value.ClassId, out _):
                Error("needs a class: pick one that exists.");
                break;
            case HasItemCondition value when !context.TryGetItem(value.Item, out _):
                Error("needs an item: pick one that exists.");
                break;
            case ItemEquippedCondition value when !context.TryGetItem(value.Item, out _):
                Error("needs an item: pick one that exists.");
                break;
            case QuestStateCondition value when !context.Definitions.Get<QuestDefinition>().TryGet(value.Quest, out _):
                Error("needs a quest: pick one that exists.");
                break;
            case MapCondition value when !context.TryGetMap(value.Map, out _):
                Error("needs a map: pick one that exists.");
                break;
            case VariableCondition value
                when !VariableDefinition.IsValidKey(value.Key)
                    || (value.OtherKey is not null && !VariableDefinition.IsValidKey(value.OtherKey)):
                Error("needs a variable key: lowercase letters, digits, underscores, or dots.");
                break;
            case HasItemCondition { Amount: < 1 }:
                Error("needs an amount of at least 1.");
                break;
            case FreeBagSlotsCondition { Slots: < 1 }:
                Error("needs at least 1 free slot.");
                break;
            case ChanceCondition { Percent: < 0 or > 100 }:
                Error("needs a chance from 0 to 100.");
                break;
            case StatCondition value:
                Formula(value.StatKey);
                break;
            case FormulaCondition value:
                Formula(value.Expression);
                break;
            case HasStatusCondition value:
                if (string.IsNullOrWhiteSpace(value.Status) && value.Category == StatusCategory.None)
                {
                    Error("needs a status key or category.");
                }

                if (value.MinStacks < 1)
                {
                    Error("needs minStacks of at least 1.");
                }

                break;
            case AllCondition value:
                Validate(context, value.Conditions, source, field + ".conditions", depth + 1, Inside("All"));
                break;
            case AnyCondition value:
                Validate(context, value.Conditions, source, field + ".conditions", depth + 1, Inside("Any"));
                break;
            case NoneCondition value:
                Validate(context, value.Conditions, source, field + ".conditions", depth + 1, Inside("None"));
                break;
        }

        string Inside(string group) => groups.Length == 0 ? group : $"{groups} > {group}";

        void Formula(string text)
        {
            if (!Formulas.Formula.TryParse(text, out var formula, out var problem))
            {
                Error($"has a formula that cannot be read: {problem?.Message}");
                return;
            }

            foreach (var name in FormulaNames.Unknown(formula))
            {
                Error($"reads '{name}', which nothing provides. Check the spelling.");
            }
        }
    }
}
