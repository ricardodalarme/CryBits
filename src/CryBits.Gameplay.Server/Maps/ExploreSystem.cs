using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>Uncovers the map around each player, a few times a second.</summary>
[System(
    Name = "rpg.explore",
    Phase = SystemPhase.Persistence,
    Reads = [typeof(Position), typeof(PlayerProfile)],
    Writes = []
)]
public sealed class ExploreSystem(ExploredStore? explored = null) : ISystem
{
    // Nobody crosses the reach of the uncovered ground in a third of a second.
    private const int Every = 10;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (
            explored is null
            || context.Tick.Tick.Value % Every != 0
            || !world.Components.TryGet<PlayerProfile>(out _)
            || !world.Components.TryGet<Position>(out _)
        )
        {
            return;
        }

        foreach (var handle in world.Query<PlayerProfile, Position>())
        {
            var position = world.Read<Position>(handle);
            if (
                context.Content.Maps.TryGet(position.Map, out var map)
                && map.Definition.Minimap is { Enabled: true, Fog: true }
            )
            {
                Explored.Reveal(
                    explored,
                    world.Entities.Key(handle),
                    position.Map,
                    map.Definition.Bounds,
                    position.Tile
                );
            }
        }
    }
}
