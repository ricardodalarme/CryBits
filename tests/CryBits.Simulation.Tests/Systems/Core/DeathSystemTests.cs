using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Scheduling;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>
/// Fixed-seed scenarios for the death and player-respawn lifecycle: transient state clearing, killer
/// attribution, respawn ticks, position restoration, and spatial-index reconciliation.
/// </summary>
public sealed class DeathSystemTests
{
    /// <summary>Death clears combat, aggro, path, movement, and transfer state and emits the fact once.</summary>
    [Fact]
    public void Death_clears_transient_state_and_emits_died()
    {
        var zone = Zone();
        var killer = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(4, 5));
        var player = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(4, 4), hp: 0);

        using (var write = zone.World.Write<CombatComponent>(player))
        {
            var combat = write.Value;
            write.Value = combat with { Target = killer, LastAttackTick = 9 };
        }

        using (var write = zone.World.Write<Aggro>(player))
        {
            var aggro = write.Value;
            write.Value = aggro with { Target = killer, Threat = 5 };
        }

        using (var write = zone.World.Write<PathFollow>(player))
        {
            write.Value = PathFollow.Empty.WithPath([Direction.Up]);
        }

        using (var write = zone.World.Write<MovementComponent>(player))
        {
            var movement = write.Value;
            write.Value = movement with { Moving = true };
        }

        zone.World.Add(
            player,
            new ZoneTransfer(
                new ZoneId(Guid.Parse("99999999-8888-4777-8666-555555555555")),
                CoreSystemTestKit.WarpMap,
                new TilePosition(5, 5),
                TransferState.Requested));

        zone.StageEvent(new DamageDealtEvent(killer, player, 10, false, new Tick(10)));
        zone.RunPhase(SystemPhase.PostSimulation, 10);

        var combatAfter = zone.World.Read<CombatComponent>(player);
        Assert.False(combatAfter.HasTarget);
        Assert.False(zone.World.Read<Aggro>(player).HasTarget);
        Assert.True(zone.World.Read<PathFollow>(player).IsComplete);
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
        Assert.False(zone.World.Read<ZoneTransfer>(player).HasTarget);
        Assert.Equal(new TilePosition(4, 4), zone.World.Read<Position>(player).Tile);

        var died = zone.Events<EntityDiedEvent>();
        Assert.Equal(1, died.Length);
        Assert.Equal(player, died[0].Entity);
        Assert.Equal(killer, died[0].Killer);

        Assert.True(zone.World.Has<Spawn>(player));
        Assert.Equal(11, zone.World.Read<Spawn>(player).RespawnAtTick);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>At the respawn tick the player returns to the class start with restored vitals.</summary>
    [Fact]
    public void Player_respawns_at_the_class_start()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        Assert.Equal(11, zone.World.Read<Spawn>(player).RespawnAtTick);

        zone.RunPhase(SystemPhase.PostSimulation, 11);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(CoreSystemTestKit.ClassStart, position.Tile);
        Assert.Equal(CoreSystemTestKit.Map, position.Map);
        Assert.Equal(Direction.Down, position.Facing);

        var vitals = zone.World.Read<VitalsComponent>(player);
        Assert.Equal(100, vitals.Hp);
        Assert.Equal(50, vitals.Mp);

        Assert.False(zone.World.Has<Spawn>(player));
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
        Assert.Equal(player, zone.Spatial.FindBlockingEntity(CoreSystemTestKit.Map, CoreSystemTestKit.ClassStart));
        Assert.Null(zone.Spatial.FindBlockingEntity(CoreSystemTestKit.Map, new TilePosition(4, 4)));
        zone.Spatial.Validate(zone.World);

        var respawned = zone.Events<EntityRespawnedEvent>();
        Assert.Equal(1, respawned.Length);
        Assert.Equal(CoreSystemTestKit.ClassStart, respawned[0].Position);
    }

    /// <summary>An NPC death schedules the respawn tick W4-I consumes and leaves the NPC dead here.</summary>
    [Fact]
    public void Npc_death_schedules_respawn_without_respawning()
    {
        var zone = Zone();
        var npc = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1), hp: 0, respawnSeconds: 2);

        zone.RunPhase(SystemPhase.PostSimulation, 10);

        Assert.Equal(0, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(new TilePosition(2, 1), zone.World.Read<Position>(npc).Tile);
        Assert.Equal(70, zone.World.Read<Spawn>(npc).RespawnAtTick);
        Assert.Equal(70, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.Equal(1, zone.Events<EntityDiedEvent>().Length);

        zone.RunPhase(SystemPhase.PostSimulation, 70);

        Assert.Equal(0, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(0, zone.Events<EntityRespawnedEvent>().Length);
        Assert.Equal(0, zone.Events<EntityDiedEvent>().Length);
    }

    /// <summary>A pending death does not emit a second death fact on a later tick.</summary>
    [Fact]
    public void Death_is_not_emitted_twice()
    {
        var zone = Zone();
        CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        Assert.Equal(1, zone.Events<EntityDiedEvent>().Length);

        zone.RunPhase(SystemPhase.PostSimulation, 11);
        Assert.Equal(0, zone.Events<EntityDiedEvent>().Length);
    }

    /// <summary>Without a damage fact the killer is null, not an absent handle.</summary>
    [Fact]
    public void Death_without_damage_has_no_killer()
    {
        var zone = Zone();
        CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);

        var died = zone.Events<EntityDiedEvent>();
        Assert.Equal(1, died.Length);
        Assert.Null(died[0].Killer);
    }

    /// <summary>Builds a zone with regeneration disabled so death does not race a regen pass.</summary>
    private static CoreZone Zone()
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            vitals: new VitalsRules(0, 0, 0));
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules));
    }
}
