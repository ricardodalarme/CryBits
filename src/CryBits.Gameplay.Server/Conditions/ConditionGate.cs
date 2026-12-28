using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>Picks the conditions an action has to check again when it applies.</summary>
internal static class ConditionGate
{
    /// <summary>
    /// The conditions that read variables. Another player's action in the same tick can change those between
    /// the request and its effects, so a one-time reward has to ask again.
    /// </summary>
    internal static ImmutableArray<Condition> Volatile(ImmutableArray<Condition> conditions)
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return [];
        }

        return [.. conditions.Where(ReadsVariables)];
    }

    private static bool ReadsVariables(Condition condition) =>
        condition switch
        {
            VariableCondition => true,
            FormulaCondition formula => Mentions(formula.Expression),
            StatCondition stat => Mentions(stat.StatKey),
            AllCondition all => all.Conditions.Any(ReadsVariables),
            AnyCondition any => any.Conditions.Any(ReadsVariables),
            NoneCondition none => none.Conditions.Any(ReadsVariables),
            _ => false,
        };

    private static bool Mentions(string formula) =>
        formula.Contains("var.", StringComparison.Ordinal) || formula.Contains("world.", StringComparison.Ordinal);
}
