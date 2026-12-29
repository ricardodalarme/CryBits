using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>Picks the conditions an action has to check again when it applies.</summary>
internal static class ConditionGate
{
    /// <summary>
    /// The conditions that can change when a variable changes. Another player's action in the same tick
    /// can change those between the request and its effects, so a one-time reward has to ask again.
    /// </summary>
    internal static ImmutableArray<Condition> Volatile(ImmutableArray<Condition> conditions)
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return [];
        }

        return [.. conditions.Where(static condition => condition.ReadsVariables)];
    }
}
