using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>Finds the places and characters an event command talks about.</summary>
internal static class EventTargets
{
    internal static WorldRect Area(EventPlacement placement) =>
        new(
            placement.Position.X * WorldUnits.PerTile,
            placement.Position.Y * WorldUnits.PerTile,
            placement.Width * WorldUnits.PerTile,
            placement.Height * WorldUnits.PerTile
        );

    // The middle of an event copy on a map.
    internal static bool TryCentre(in SystemContext context, MapId map, Guid placement, out WorldPosition centre)
    {
        centre = default;
        if (
            !context.Content.Maps.TryGet(map, out var content)
            || content.Definition.Events.FirstOrDefault(one => one.Key == placement) is not { } place
        )
        {
            return false;
        }

        var area = Area(place);
        centre = new WorldPosition(area.X + (area.Width / 2), area.Y + (area.Height / 2));
        return true;
    }

    // Who a command moves: the player, or the closest living NPC of the kind on their map.
    internal static bool TryCast(
        in SystemContext context,
        EntityHandle actor,
        ContentId<NpcDefinition> npc,
        out EntityHandle cast
    )
    {
        var world = context.World;
        cast = actor;
        if (npc.IsEmpty)
        {
            return true;
        }

        var from = world.Read<Position>(actor);
        cast = EntityHandle.None;
        var closest = long.MaxValue;
        foreach (var other in world.Query<NpcState>())
        {
            if (
                world.Read<NpcState>(other).Definition != npc
                || NpcSight.Apart(world, actor, other)
                || !world.Has<Position>(other)
                || (world.Has<VitalPools>(other) && world.Read<VitalPools>(other).IsDead)
            )
            {
                continue;
            }

            var at = world.Read<Position>(other);
            var distance = at.World.DistanceSquared(from.World);
            if (at.Map == from.Map && distance < closest)
            {
                closest = distance;
                cast = other;
            }
        }

        return cast != EntityHandle.None;
    }
}
