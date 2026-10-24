using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Steps;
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

    /// <summary>Two players respawning on one class start take distinct free tiles.</summary>
    [Fact]
    public void Two_players_respawning_together_take_distinct_tiles()
    {
        var zone = Zone();
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(3, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        Assert.True(zone.World.Has<Spawn>(first));
        Assert.True(zone.World.Has<Spawn>(second));

        zone.RunPhase(SystemPhase.PostSimulation, 11);

        var firstTile = zone.World.Read<Position>(first).Tile;
        var secondTile = zone.World.Read<Position>(second).Tile;
        Assert.NotEqual(firstTile, secondTile);
        Assert.Equal(CoreSystemTestKit.ClassStart, firstTile);
        Assert.Equal(new TilePosition(1, 0), secondTile);
        Assert.Equal(100, zone.World.Read<VitalsComponent>(first).Hp);
        Assert.Equal(100, zone.World.Read<VitalsComponent>(second).Hp);
        Assert.Equal(2, zone.Events<EntityRespawnedEvent>().Length);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A blocked class start falls back to the first free cardinal neighbour.</summary>
    [Fact]
    public void Blocked_class_start_picks_an_adjacent_tile()
    {
        var zone = Zone(blocked: tile => tile == CoreSystemTestKit.ClassStart);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        zone.RunPhase(SystemPhase.PostSimulation, 11);

        Assert.Equal(new TilePosition(1, 0), zone.World.Read<Position>(player).Tile);
        Assert.Equal(1, zone.Events<EntityRespawnedEvent>().Length);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>When the class start and every neighbour are unavailable, the respawn defers.</summary>
    [Fact]
    public void Occupied_class_start_and_neighbours_defer_the_respawn()
    {
        var zone = Zone(blocked: tile =>
            tile == new TilePosition(1, 1)
            || tile == new TilePosition(1, 0)
            || tile == new TilePosition(2, 1)
            || tile == new TilePosition(1, 2)
            || tile == new TilePosition(0, 1));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        zone.RunPhase(SystemPhase.PostSimulation, 11);

        Assert.Equal(new TilePosition(4, 4), zone.World.Read<Position>(player).Tile);
        Assert.Equal(0, zone.World.Read<VitalsComponent>(player).Hp);
        Assert.Equal(12, zone.World.Read<Spawn>(player).RespawnAtTick);
        Assert.Equal(0, zone.Events<EntityRespawnedEvent>().Length);
        zone.Spatial.Validate(zone.World);

        zone.RunPhase(SystemPhase.PostSimulation, 12);
        Assert.Equal(13, zone.World.Read<Spawn>(player).RespawnAtTick);
    }

    /// <summary>A respawn that changes map emits a warp fact as well as the respawn fact.</summary>
    [Fact]
    public void Cross_map_respawn_emits_a_warp()
    {
        var zone = CrossMapZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        zone.RunPhase(SystemPhase.PostSimulation, 11);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(CoreSystemTestKit.WarpMap, position.Map);
        Assert.Equal(CoreSystemTestKit.ClassStart, position.Tile);
        Assert.Equal(100, zone.World.Read<VitalsComponent>(player).Hp);
        Assert.Equal(1, zone.Events<EntityRespawnedEvent>().Length);

        var warped = zone.Events<EntityWarpedEvent>();
        Assert.Equal(1, warped.Length);
        Assert.Equal(CoreSystemTestKit.Map, warped[0].FromMap);
        Assert.Equal(CoreSystemTestKit.WarpMap, warped[0].ToMap);
        Assert.Equal(CoreSystemTestKit.ClassStart, warped[0].Position);

        Assert.Null(zone.Spatial.FindBlockingEntity(CoreSystemTestKit.Map, new TilePosition(4, 4)));
        Assert.Equal(player, zone.Spatial.FindBlockingEntity(CoreSystemTestKit.WarpMap, CoreSystemTestKit.ClassStart));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Death snaps a mid-step sub-tile position back to the tile centre.</summary>
    [Fact]
    public void Mid_step_death_snaps_the_corpse_to_the_tile_centre()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);
        var centre = MovementKernel.TileCenter(new TilePosition(4, 4));

        using (var write = zone.World.Write<Position>(player))
        {
            write.Value = new Position(CoreSystemTestKit.Map, new TilePosition(4, 4), new WorldPosition(centre.X + 300, centre.Y), Direction.Right);
        }

        using (var write = zone.World.Write<MovementComponent>(player))
        {
            var movement = write.Value;
            write.Value = movement with
            {
                Target = MovementKernel.TileCenter(new TilePosition(5, 4)),
                Destination = new TilePosition(5, 4),
                Direction = Direction.Right,
                Moving = true,
            };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 10);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(centre, position.World);
        var movementAfter = zone.World.Read<MovementComponent>(player);
        Assert.False(movementAfter.Moving);
        Assert.Equal(new TilePosition(4, 4), movementAfter.Destination);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>An external revive clears the ledger so the next death is not instant.</summary>
    [Fact]
    public void Revive_then_die_schedules_a_fresh_respawn()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(4, 4), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        Assert.Equal(11, zone.World.Read<Spawn>(player).RespawnAtTick);

        using (var write = zone.World.Write<VitalsComponent>(player))
        {
            var vitals = write.Value;
            write.Value = vitals with { Hp = vitals.MaxHp };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 11);
        Assert.Equal(0, zone.World.Read<Spawn>(player).RespawnAtTick);
        Assert.Equal(0, zone.Events<EntityRespawnedEvent>().Length);

        using (var write = zone.World.Write<VitalsComponent>(player))
        {
            var vitals = write.Value;
            write.Value = vitals with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 12);
        Assert.Equal(13, zone.World.Read<Spawn>(player).RespawnAtTick);
        Assert.Equal(1, zone.Events<EntityDiedEvent>().Length);
        Assert.Equal(0, zone.Events<EntityRespawnedEvent>().Length);

        zone.RunPhase(SystemPhase.PostSimulation, 13);
        Assert.Equal(CoreSystemTestKit.ClassStart, zone.World.Read<Position>(player).Tile);
    }

    /// <summary>A second NPC death is recorded after W4-I resets its sentinel.</summary>
    [Fact]
    public void Npc_can_die_again_after_respawn()
    {
        var zone = Zone();
        var npc = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1), hp: 0);

        zone.RunPhase(SystemPhase.PostSimulation, 10);
        Assert.Equal(1, zone.Events<EntityDiedEvent>().Length);
        Assert.Equal(70, zone.World.Read<NpcState>(npc).RespawnTick);

        // W4-I respawns the NPC: vitals restored and NpcState.RespawnTick reset; Spawn may retain its tick.
        using (var write = zone.World.Write<VitalsComponent>(npc))
        {
            var vitals = write.Value;
            write.Value = vitals with { Hp = vitals.MaxHp };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            var state = write.Value;
            write.Value = state with { RespawnTick = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 70);
        Assert.Equal(0, zone.Events<EntityDiedEvent>().Length);
        Assert.Equal(0, zone.World.Read<Spawn>(npc).RespawnAtTick);

        using (var write = zone.World.Write<VitalsComponent>(npc))
        {
            var vitals = write.Value;
            write.Value = vitals with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 71);
        Assert.Equal(1, zone.Events<EntityDiedEvent>().Length);
        Assert.Equal(131, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.Equal(131, zone.World.Read<Spawn>(npc).RespawnAtTick);
    }

    /// <summary>Builds a zone with regeneration disabled so death does not race a regen pass.</summary>
    private static CoreZone Zone(Func<TilePosition, bool>? blocked = null)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            vitals: new VitalsRules(0, 0, 0));
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules, blocked));
    }

    /// <summary>Builds a zone whose class starts on the secondary map.</summary>
    private static CoreZone CrossMapZone()
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            vitals: new VitalsRules(0, 0, 0));
        return CoreSystemTestKit.NewZone(
            CoreSystemTestKit.NewContent(
                rules,
                classStartMap: CoreSystemTestKit.WarpMap,
                includeWarpMap: true));
    }
}
