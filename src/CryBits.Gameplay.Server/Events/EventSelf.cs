using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;

namespace CryBits.Gameplay.Server.Events;

/// <summary>Turns <c>self.</c> variables into the variables of one placement.</summary>
internal static class EventSelf
{
    internal static string Key(string key, Guid placement) =>
        key.StartsWith(EventDefinition.SelfPrefix, StringComparison.Ordinal)
            ? $"e.{placement:N}.{key[EventDefinition.SelfPrefix.Length..]}"
            : key;

    internal static ImmutableArray<Condition> Bind(ImmutableArray<Condition> conditions, Guid placement) =>
        conditions.IsDefaultOrEmpty ? conditions : [.. conditions.Select(condition => Bind(condition, placement))];

    internal static Effect Bind(Effect effect, Guid placement)
    {
        if (effect is SetVariableEffect set)
        {
            effect = set with { Key = Key(set.Key, placement) };
        }

        if (
            BindFormula(effect.AmountFormula, placement) is var formula
            && !ReferenceEquals(formula, effect.AmountFormula)
        )
        {
            effect = effect with { AmountFormula = formula };
        }

        return effect.Conditions.IsDefaultOrEmpty
            ? effect
            : effect with
            {
                Conditions = Bind(effect.Conditions, placement),
            };
    }

    private static Condition Bind(Condition condition, Guid placement) =>
        condition switch
        {
            VariableCondition value => value with
            {
                Key = Key(value.Key, placement),
                OtherKey = value.OtherKey is null ? null : Key(value.OtherKey, placement),
            },
            FormulaCondition value => value with { Expression = BindFormula(value.Expression, placement)! },
            StatCondition value => value with { StatKey = BindFormula(value.StatKey, placement)! },
            AllCondition value => value with { Conditions = Bind(value.Conditions, placement) },
            AnyCondition value => value with { Conditions = Bind(value.Conditions, placement) },
            NoneCondition value => value with { Conditions = Bind(value.Conditions, placement) },
            _ => condition,
        };

    private static string? BindFormula(string? expression, Guid placement)
    {
        if (
            string.IsNullOrEmpty(expression)
            || (
                !expression.Contains("var.self.", StringComparison.Ordinal)
                && !expression.Contains("world.self.", StringComparison.Ordinal)
            )
        )
        {
            return expression;
        }

        return ReplaceSelf(
            ReplaceSelf(expression, "var.self.", $"var.e.{placement:N}."),
            "world.self.",
            $"world.e.{placement:N}."
        );
    }

    private static string ReplaceSelf(string text, string prefix, string bound)
    {
        var start = 0;
        while ((start = text.IndexOf(prefix, start, StringComparison.Ordinal)) >= 0)
        {
            if (start == 0 || !(char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '.'))
            {
                text = string.Concat(text.AsSpan(0, start), bound, text.AsSpan(start + prefix.Length));
                start += bound.Length;
            }
            else
            {
                start += prefix.Length;
            }
        }

        return text;
    }
}
