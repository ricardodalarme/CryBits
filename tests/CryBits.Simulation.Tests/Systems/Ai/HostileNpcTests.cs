using CryBits.Content.Definitions;
using CryBits.Simulation.Systems.Death;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Contracts.Movement.Free;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Tests.Systems.Core;
using CombatComponent = CryBits.Contracts.Components.Combat;
using MovementComponent = CryBits.Contracts.Components.Movement;
using SpawnComponent = CryBits.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Contracts.Components.Vitals;
using CoreStateHasher = CryBits.Simulation.Tests.Systems.Core.StateHasher;

namespace CryBits.Simulation.Tests.Systems.Ai;

/// <summary>
/// Fixed-seed proof that an aggressive NPC chases, attacks on its cooldown, gives up when the player leaves
/// its aggro range, and that its blows kill a player and let the player respawn at the class start.
/// </summary>
public sealed class HostileNpcTests
{
    private static readonly TileRect Arena = new(0, 0, 16, 16);

    /// <summary>Two runs of the chase-attack-give-up scenario share every observation and hash identically.</summary>
    [Fact]
    public void A_hostile_npc_chases_attacks_and_gives_up_deterministically()
    {
        ChaseRun first = RunChaseAndGiveUp();
        ChaseRun second = RunChaseAndGiveUp();

        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(first.FirstDamageTick, second.FirstDamageTick);
        Assert.Equal(first.SecondDamageTick, second.SecondDamageTick);
        Assert.Equal(first.DamageAmounts, second.DamageAmounts);

        Assert.True(first.DamageAmounts.Length >= 2, "at least two hits must land before the player leaves.");
        Assert.True(first.MovedCloser, "the NPC must chase before it is in reach.");
        Assert.True(first.AggroAcquired, "the NPC must select the nearby player.");
        Assert.True(first.FirstDamageTick > 0, "the NPC must hit the player inside its reach.");
        Assert.True(first.SecondDamageTick - first.FirstDamageTick >= CombatCooldown,
            $"two attacks must respect the {CombatCooldown}-tick cooldown, but they were {first.SecondDamageTick - first.FirstDamageTick} ticks apart.");
        Assert.True(first.GaveUp, "the NPC must drop a target that leaves its aggro range.");
        Assert.True(first.NoDamageAfterGiveUp, "a given-up NPC must stop attacking.");
        Assert.True(first.StoppedAfterGiveUp, "a given-up NPC must stop moving and planning.");
    }

    /// <summary>A fixed-seed NPC kill leaves the player dead and then respawns them at the class start.</summary>
    [Fact]
    public void A_hostile_npc_kills_a_player_who_respawns_at_the_class_start()
    {
        KillRun first = RunKillAndRespawn();
        KillRun second = RunKillAndRespawn();

        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(first.DeathTick, second.DeathTick);
        Assert.Equal(first.RespawnTick, second.RespawnTick);
        Assert.Equal(first.DamageTicks, second.DamageTicks);
        Assert.Equal(first.DamageAmounts, second.DamageAmounts);

        Assert.True(first.Killed, "the hostile NPC must reduce the player to zero hit points.");
        Assert.True(first.DeathTick > 0);
        Assert.Equal(1, first.Deaths);
        Assert.Equal(1, first.DeathKillerMatches);
        Assert.True(first.Respawned, "the dead player must respawn.");
        Assert.Equal(first.DeathTick + (CryBits.Content.Rules.DeathRules.DefaultRespawnSeconds * 30), first.RespawnTick);
        Assert.Equal(ClassStart, first.RespawnPosition);
        Assert.Equal(AiTestKit.Map, first.RespawnMap);
        Assert.Equal(100, first.RespawnHp);
        Assert.True(first.RespawnLedgerCleared, "the respawn must clear the player's spawn ledger.");
        Assert.True(first.GaveUpAfterRespawn, "the NPC must drop a respawned player outside its aggro range.");
        Assert.True(first.NoDamageAfterRespawn, "the NPC must not hit a player far outside its aggro range.");
    }

    private const int CombatCooldown = 23;
    private static readonly TilePosition ClassStart = new(1, 1);

    private static CoreZone NewZone() =>
        CoreSystemTestKit.NewZone(
            AiTestKit.NewContent(
                bounds: Arena,
                npcSpeed: 64,
                aggroRangeTiles: 4),
            withSystems: true,
            additional: [new AggroSystem(), new NpcBrainSystem()]);

    private static void SetCombatCooldown(CoreZone zone, EntityHandle handle, int cooldown)
    {
        using var write = zone.World.Write<CombatComponent>(handle);
        write.Value = write.Value with { CooldownTicks = cooldown };
    }

    private static ChaseRun RunChaseAndGiveUp()
    {
        CoreZone zone = NewZone();
        EntityHandle npc = AiTestKit.AddNpc(
            zone.World, zone.Spatial, 1, new TilePosition(1, 4), AiTestKit.AggressiveNpc);
        EntityHandle player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 2, new TilePosition(4, 4), hp: 100);
        SetCombatCooldown(zone, npc, CombatCooldown);
        SetCombatCooldown(zone, player, CombatCooldown);

        var damageTicks = new List<long>();
        var damageAmounts = new List<int>();
        var aggroAcquired = false;
        var movedCloser = false;
        var gaveUp = false;
        var noDamageAfterGiveUp = true;
        var stoppedAfterGiveUp = false;
        WorldPosition stopPosition = default;
        uint sequence = 0;

        WorldPosition initialDistanceFrom = zone.World.Read<Position>(npc).World;
        WorldPosition playerAtStart = zone.World.Read<Position>(player).World;
        var distanceBefore = initialDistanceFrom.DistanceSquared(playerAtStart);

        for (var tick = 1L; tick <= 400; tick++)
        {
            if (!gaveUp && damageTicks.Count >= 2)
            {
                // Once two hits have landed, walk the player east out of the NPC's four-tile aggro range.
                sequence++;
                zone.Boundary.Commands.Add(new MoveCommand(player, sequence, Heading.Right.Value, MovementMode.Walk));
            }

            zone.RunPhase(SystemPhase.Simulation, tick);
            ReadOnlySpan<DamageDealtEvent> damage = zone.Events<DamageDealtEvent>();
            for (var index = 0; index < damage.Length; index++)
            {
                if (damage[index].Attacker == npc && damage[index].Victim == player)
                {
                    damageTicks.Add(tick);
                    damageAmounts.Add(damage[index].Amount);
                    if (gaveUp)
                    {
                        noDamageAfterGiveUp = false;
                    }
                }
            }

            zone.RunPhase(SystemPhase.PostSimulation, tick);

            if (zone.World.Has<Aggro>(npc) && zone.World.Read<Aggro>(npc).Target == player)
            {
                aggroAcquired = true;
            }

            if (damageTicks.Count == 0)
            {
                WorldPosition now = zone.World.Read<Position>(npc).World;
                WorldPosition playerNow = zone.World.Read<Position>(player).World;
                if (now.DistanceSquared(playerNow) < distanceBefore)
                {
                    movedCloser = true;
                }
            }

            if (!gaveUp
                && damageTicks.Count >= 2
                && zone.World.Read<Aggro>(npc).Target != player
                && !zone.World.Read<PathFollow>(npc).Active
                && !zone.World.Read<MovementComponent>(npc).Moving)
            {
                gaveUp = true;
                stopPosition = zone.World.Read<Position>(npc).World;
            }

            if (gaveUp && tick > 200)
            {
                stoppedAfterGiveUp = zone.World.Read<Position>(npc).World == stopPosition
                    && !zone.World.Read<PathFollow>(npc).Active
                    && !zone.World.Read<MovementComponent>(npc).Moving
                    && zone.World.Read<Aggro>(npc).Target != player
                    && zone.World.Read<NpcState>(npc).Target == EntityHandle.None;
                break;
            }
        }

        return new ChaseRun(
            CoreStateHasher.Hash(zone.World),
            damageTicks.Count > 0 ? damageTicks[0] : 0,
            damageTicks.Count > 1 ? damageTicks[1] : 0,
            [.. damageAmounts],
            aggroAcquired,
            movedCloser,
            gaveUp,
            noDamageAfterGiveUp,
            stoppedAfterGiveUp);
    }

    private static KillRun RunKillAndRespawn()
    {
        CoreZone zone = NewZone();
        EntityHandle npc = AiTestKit.AddNpc(
            zone.World, zone.Spatial, 1, new TilePosition(6, 4), AiTestKit.AggressiveNpc);
        EntityHandle player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 2, new TilePosition(5, 4), hp: 100);
        SetCombatCooldown(zone, npc, CombatCooldown);
        SetCombatCooldown(zone, player, CombatCooldown);

        var damageTicks = new List<long>();
        var damageAmounts = new List<int>();
        long deathTick = 0;
        long respawnTick = 0;
        var deathKillerMatches = 0;
        var deaths = 0;
        TilePosition respawnPosition = default;
        MapId respawnMap = default;
        var respawnHp = 0;
        var respawnLedgerCleared = false;
        var killed = false;
        var respawned = false;
        var gaveUpAfterRespawn = false;
        var noDamageAfterRespawn = true;

        for (var tick = 1L; tick <= 600; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
            ReadOnlySpan<DamageDealtEvent> damage = zone.Events<DamageDealtEvent>();
            for (var index = 0; index < damage.Length; index++)
            {
                if (damage[index].Attacker == npc && damage[index].Victim == player)
                {
                    damageTicks.Add(tick);
                    damageAmounts.Add(damage[index].Amount);
                    if (respawned)
                    {
                        noDamageAfterRespawn = false;
                    }
                }
            }

            zone.RunPhase(SystemPhase.PostSimulation, tick);

            ReadOnlySpan<EntityDiedEvent> died = zone.Events<EntityDiedEvent>();
            for (var index = 0; index < died.Length; index++)
            {
                if (died[index].Entity == player && died[index].Killer == npc)
                {
                    deathKillerMatches++;
                    deaths++;
                    deathTick = tick;
                    killed = true;
                }
            }

            ReadOnlySpan<EntityRespawnedEvent> respawnedEvents = zone.Events<EntityRespawnedEvent>();
            for (var index = 0; index < respawnedEvents.Length; index++)
            {
                if (respawnedEvents[index].Entity == player && !respawned)
                {
                    respawned = true;
                    respawnTick = tick;
                    Position position = zone.World.Read<Position>(player);
                    respawnPosition = position.Tile;
                    respawnMap = position.Map;
                    respawnHp = zone.World.Read<VitalsComponent>(player).Hp;
                    respawnLedgerCleared = !zone.World.Has<SpawnComponent>(player);
                }
            }

            if (respawned && tick > respawnTick + 60)
            {
                gaveUpAfterRespawn = zone.World.Read<Aggro>(npc).Target != player
                    && zone.World.Read<NpcState>(npc).Target == EntityHandle.None
                    && !zone.World.Read<PathFollow>(npc).Active;
                break;
            }
        }

        return new KillRun(
            CoreStateHasher.Hash(zone.World),
            killed,
            respawned,
            deathTick,
            respawnTick,
            deaths,
            deathKillerMatches,
            respawnPosition,
            respawnMap,
            respawnHp,
            respawnLedgerCleared,
            gaveUpAfterRespawn,
            noDamageAfterRespawn,
            [.. damageTicks],
            [.. damageAmounts]);
    }

    private sealed record ChaseRun(
        ContentHash Hash,
        long FirstDamageTick,
        long SecondDamageTick,
        int[] DamageAmounts,
        bool AggroAcquired,
        bool MovedCloser,
        bool GaveUp,
        bool NoDamageAfterGiveUp,
        bool StoppedAfterGiveUp);

    private sealed record KillRun(
        ContentHash Hash,
        bool Killed,
        bool Respawned,
        long DeathTick,
        long RespawnTick,
        int Deaths,
        int DeathKillerMatches,
        TilePosition RespawnPosition,
        MapId RespawnMap,
        int RespawnHp,
        bool RespawnLedgerCleared,
        bool GaveUpAfterRespawn,
        bool NoDamageAfterRespawn,
        long[] DamageTicks,
        int[] DamageAmounts);
}
