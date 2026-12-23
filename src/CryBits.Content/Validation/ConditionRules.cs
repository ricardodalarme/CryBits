using System.Collections.Immutable;
using CryBits.Content.Definitions;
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
        string field)
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return;
        }

        for (var index = 0; index < conditions.Length; index++)
        {
            Validate(context, conditions[index], source, FormattableString.Invariant($"{field}[{index}]"));
        }
    }

    private static void Validate(ValidationContext context, Condition condition, string source, string field)
    {
        void Error(string problem) => context.Error(
            ValidationCodes.InvalidCondition,
            FormattableString.Invariant($"The condition at '{field}' {problem}"),
            source);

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
                Validate(context, value.Conditions, source, field + ".conditions");
                break;
            case AnyCondition value:
                Validate(context, value.Conditions, source, field + ".conditions");
                break;
            case NoneCondition value:
                Validate(context, value.Conditions, source, field + ".conditions");
                break;
        }

        void Formula(string text)
        {
            if (!Formulas.Formula.TryParse(text, out var formula, out var problem))
            {
                Error($"has a formula that cannot be read: {problem?.Message}");
                return;
            }

            foreach (var name in FormulaNames.Unknown(formula!))
            {
                Error($"reads '{name}', which nothing provides. Check the spelling.");
            }
        }
    }
}
