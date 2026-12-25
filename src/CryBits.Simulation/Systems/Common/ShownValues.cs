using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Components;
using CryBits.Core.Collections;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Variables;

namespace CryBits.Simulation.Systems.Common;

/// <summary>The values of the text codes in words a player is shown.</summary>
internal static class ShownValues
{
    /// <summary>The values of the codes some words use, for the player who reads them.</summary>
    internal static TextValues Of(
        in SystemContext context,
        EntityHandle actor,
        IEnumerable<LocalizationKey> keys,
        VariableStore? variables)
    {
        var values = default(TextValues);
        var character = context.World.Entities.Key(actor);
        foreach (var code in TextCodes.Of(context.Content.Localization, keys))
        {
            values.Add(FixedString64.From(Value(context, code, variables, character)));
        }

        return values;
    }

    /// <summary>Keeps the values of the question a player is being asked, which stays on screen.</summary>
    internal static void Refresh(
        in SystemContext context,
        EntityHandle actor,
        IEnumerable<LocalizationKey> keys,
        VariableStore? variables)
    {
        var world = context.World;
        if (!world.Components.TryGet<TextValues>(out _) || !world.Has<TextValues>(actor))
        {
            return;
        }

        var values = Of(context, actor, keys, variables);
        if (values.Count == 0 || world.Read<TextValues>(actor) == values)
        {
            return;
        }

        using var write = world.Write<TextValues>(actor);
        write.Value = values;
    }

    private static string Value(
        in SystemContext context, string code, VariableStore? variables, Core.Ids.EntityKey character)
    {
        if (code == "time")
        {
            var minute = WorldTime.Minute(context);
            return FormattableString.Invariant($"{minute / 60:00}:{minute % 60:00}");
        }

        return variables?.InterpolateText("{" + code + "}", character) ?? "0";
    }
}
