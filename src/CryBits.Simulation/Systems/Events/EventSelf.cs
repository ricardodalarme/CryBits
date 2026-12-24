using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Simulation.Systems.Events;

/// <summary>Turns <c>self.</c> variables into the variables of one placement.</summary>
internal static class EventSelf
{
    internal static string Key(string key, Guid placement) =>
        key.StartsWith(EventDefinition.SelfPrefix, StringComparison.Ordinal)
            ? $"e.{placement:N}.{key[EventDefinition.SelfPrefix.Length..]}"
            : key;

    internal static ImmutableArray<Condition> Bind(ImmutableArray<Condition> conditions, Guid placement) =>
        conditions.IsDefaultOrEmpty
            ? conditions
            : [.. conditions.Select(condition => Bind(condition, placement))];

    internal static Effect Bind(Effect effect, Guid placement)
    {
        if (effect is SetVariableEffect set)
        {
            effect = set with { Key = Key(set.Key, placement) };
        }

        return effect.Conditions.IsDefaultOrEmpty
            ? effect
            : effect with { Conditions = Bind(effect.Conditions, placement) };
    }

    private static Condition Bind(Condition condition, Guid placement) => condition switch
    {
        VariableCondition value => value with
        {
            Key = Key(value.Key, placement),
            OtherKey = value.OtherKey is null ? null : Key(value.OtherKey, placement),
        },
        AllCondition value => value with { Conditions = Bind(value.Conditions, placement) },
        AnyCondition value => value with { Conditions = Bind(value.Conditions, placement) },
        NoneCondition value => value with { Conditions = Bind(value.Conditions, placement) },
        _ => condition,
    };
}
