using CryBits.Contracts.Effects;
using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Contracts.Movement;

namespace CryBits.Simulation.Movement;

/// <summary>Tells players of the moments to show that only the server knows of.</summary>
internal static class ImpactCues
{
    /// <summary>Shows an effect on a character.</summary>
    /// <param name="context">The system context.</param>
    /// <param name="world">The world.</param>
    /// <param name="visual">The effect, or none.</param>
    /// <param name="on">The character hit.</param>
    /// <param name="source">Who did it.</param>
    /// <param name="onBlow">Whether it waits for the attacker's swing to reach the character.</param>
    /// <param name="swing">Whether it is the attacker's own swing.</param>
    public static void On(
        in SystemContext context,
        World world,
        ContentId<VisualEffectDefinition>? visual,
        EntityHandle on,
        EntityHandle source,
        bool onBlow = false,
        bool swing = false)
    {
        if (visual is not { } shown || context.Events is null || !world.Has<Position>(on))
        {
            return;
        }

        var position = world.Read<Position>(on);
        context.Events.Emit(
            new VisualCueEvent(on, shown, position.Map, position.World, context.Tick.Tick, source, onBlow, swing));
    }

    /// <summary>Shows on a character the effects the game gives to someone appearing.</summary>
    /// <param name="context">The system context.</param>
    /// <param name="world">The world.</param>
    /// <param name="who">Who came back to life or warped.</param>
    public static void Appeared(in SystemContext context, World world, EntityHandle who)
    {
        foreach (var effect in context.Content.Definitions.VisualEffects.Items)
        {
            if (effect.Moment == VisualEffectMoment.Appear)
            {
                On(context, world, effect.Id, who, who);
            }
        }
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
