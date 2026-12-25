using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Components;
using CryBits.Core.Collections;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Variables;

namespace CryBits.Simulation.Systems.Common;

/// <summary>Tells a player the values of the text codes in words they are about to be shown.</summary>
internal static class ShownValues
{
    /// <summary>Writes the values; <see langword="true"/> when they changed.</summary>
    internal static bool Refresh(
        in SystemContext context,
        EntityHandle actor,
        IEnumerable<LocalizationKey> keys,
        VariableStore? variables)
    {
        var world = context.World;
        if (!world.Components.TryGet<TextValues>(out _) || !world.Has<TextValues>(actor))
        {
            return false;
        }

        var codes = TextCodes.Of(context.Content.Localization, keys);
        if (codes.IsEmpty)
        {
            return false;
        }

        var character = world.Entities.Key(actor);
        var values = default(TextValues);
        foreach (var code in codes)
        {
            values.Add(FixedString64.From(Value(context, code, variables, character)));
        }

        if (world.Read<TextValues>(actor) == values)
        {
            return false;
        }

        using var write = world.Write<TextValues>(actor);
        write.Value = values;
        return true;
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
