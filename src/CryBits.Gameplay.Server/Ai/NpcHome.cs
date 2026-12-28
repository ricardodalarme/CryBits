using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Ai;

/// <summary>Where an NPC belongs at this time of day.</summary>
internal static class NpcHome
{
    /// <summary>The placement an NPC came from, when its map still has it.</summary>
    internal static NpcPlacement? Placement(in SystemContext context, World world, EntityHandle npc)
    {
        if (
            !world.Has<Spawn>(npc)
            || !world.Has<NpcState>(npc)
            || !context.Content.Maps.TryGet(world.Read<Spawn>(npc).SpawnMap, out var map)
        )
        {
            return null;
        }

        var index = world.Read<NpcState>(npc).SpawnIndex;
        var placements = map.Definition.Npcs;
        return index >= 0 && NpcKit.PlacementOf(index) < placements.Length
            ? placements[NpcKit.PlacementOf(index)]
            : null;
    }

    /// <summary>The night tile of its placement by night, else the tile it appeared on.</summary>
    internal static TilePosition Tile(in SystemContext context, World world, EntityHandle npc) =>
        Placement(context, world, npc)?.NightPosition is { } night
        && context.Content.Rules.Clock.IsNight(WorldTime.Minute(context))
            ? night
            : world.Read<Spawn>(npc).SpawnTile;
}
