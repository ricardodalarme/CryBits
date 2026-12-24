using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using Position = CryBits.Contracts.Components.Position;

namespace CryBits.Simulation.Systems.Common;

/// <summary>Tells players where an attack or a spell landed, which only the server knows.</summary>
internal static class ImpactCues
{
    /// <summary>Shows an effect on a character.</summary>
    /// <param name="context">The system context.</param>
    /// <param name="world">The world.</param>
    /// <param name="visual">The effect, or none.</param>
    /// <param name="on">The character hit.</param>
    /// <param name="source">Who did it.</param>
    /// <param name="onBlow">Whether it waits for the attacker's swing to reach the character.</param>
    public static void On(
        in SystemContext context,
        World world,
        ContentId<VisualEffectDefinition>? visual,
        EntityHandle on,
        EntityHandle source,
        bool onBlow = false)
    {
        if (visual is not { } shown || context.Events is null || !world.Has<Position>(on))
        {
            return;
        }

        var position = world.Read<Position>(on);
        context.Events.Emit(new VisualCueEvent(on, shown, position.Map, position.World, context.Tick.Tick, source, onBlow));
    }

    /// <summary>Shows an effect at a place: a wall, the end of a range, the middle of a burst.</summary>
    /// <param name="context">The system context.</param>
    /// <param name="visual">The effect, or none.</param>
    /// <param name="map">The map.</param>
    /// <param name="at">The place.</param>
    /// <param name="source">Who did it.</param>
    public static void At(
        in SystemContext context,
        ContentId<VisualEffectDefinition>? visual,
        MapId map,
        WorldPosition at,
        EntityHandle source)
    {
        if (visual is { } shown)
        {
            context.Events?.Emit(new VisualCueEvent(EntityHandle.None, shown, map, at, context.Tick.Tick, source));
        }
    }
}
