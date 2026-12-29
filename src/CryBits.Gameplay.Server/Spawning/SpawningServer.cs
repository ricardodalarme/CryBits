using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Spawning;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class SpawningServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new NpcSpawnSystem(
                ZoneServiceLookup.Optional<ZoneCopy>(services),
                ZoneServiceLookup.Optional<EventStage>(services)
            ))
            .AddSystem<NpcRespawnSystem>()
            .View(Drawn)
            .SendEvent(static (in EntityRespawnedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }

    // An NPC and a ground item store no appearance (ADR-050): it comes from their definition.
    private static Appearance? Drawn(in ViewContext context)
    {
        var world = context.Zone.World;
        if (world.Has<Appearance>(context.Entity))
        {
            return world.Read<Appearance>(context.Entity);
        }

        var definitions = context.Zone.Content.Definitions;
        if (world.Has<NpcState>(context.Entity))
        {
            return
                definitions.Npcs.TryGet(world.Read<NpcState>(context.Entity).Definition, out var npc)
                && !npc.Sprite.IsEmpty
                ? new Appearance(npc.Sprite, 0, 0, 0, 0)
                : null;
        }

        return
            world.Has<GroundItem>(context.Entity)
            && definitions.Items.TryGet(world.Read<GroundItem>(context.Entity).Item, out var item)
            && !item.Icon.IsEmpty
            ? new Appearance(item.Icon, 0, 0, 0, 0)
            : null;
    }
}
