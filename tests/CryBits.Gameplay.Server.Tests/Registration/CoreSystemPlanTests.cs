using CryBits.Content.Rules;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Tests.Progression;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Registration;

/// <summary>
/// Verifies that the five core systems form one accepted, deterministic schedule and that a fixed
/// sixty-tick scenario produces the same authoritative state hash on every run.
/// </summary>
public sealed class CoreSystemPlanTests
{
    /// <summary>The declared plan is accepted and orders the shared writers explicitly.</summary>
    [Fact]
    public void Graph_accepts_the_declared_plan()
    {
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent());

        Assert.Equal(5, zone.Graph.Systems.Count);

        var movement = IndexOf(zone, typeof(MovementSystem));
        var combat = IndexOf(zone, typeof(CombatSystem));
        var regen = IndexOf(zone, typeof(VitalsRegenSystem));
        var leveling = IndexOf(zone, typeof(LevelingSystem));
        var death = IndexOf(zone, typeof(DeathSystem));

        Assert.True(movement < combat);
        Assert.True(combat < regen);
        Assert.True(leveling < death);

        Assert.Equal(SystemPhase.Simulation, zone.Graph.Systems[movement].Phase);
        Assert.Equal(SystemPhase.Simulation, zone.Graph.Systems[combat].Phase);
        Assert.Equal(SystemPhase.Simulation, zone.Graph.Systems[regen].Phase);
        Assert.Equal(SystemPhase.PostSimulation, zone.Graph.Systems[leveling].Phase);
        Assert.Equal(SystemPhase.PostSimulation, zone.Graph.Systems[death].Phase);
        Assert.Empty(zone.Graph.ReadWriteHazards);
    }

    /// <summary>A Simulation-phase producer drives leveling through the real event handoff.</summary>
    [Fact]
    public void Producer_award_levels_the_player_end_to_end()
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            vitals: new VitalsRules(0, 0, 0),
            progression: new ProgressionRules(100, 1000, 10, 3, 100)
        );

        var producer = new TestExperienceProducer();
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules), additional: [producer]);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        producer.Schedule(2, player, 200);

        zone.RunTick(0);
        zone.RunTick(1);
        zone.RunTick(2);

        Assert.Equal(2, zone.World.Read<ProgressionState>(player).Level);
        Assert.Equal(3, zone.World.Read<ProgressionState>(player).StatPoints);
    }

    /// <summary>The state hash covers the NPC respawn sentinel and a pending zone transfer.</summary>
    [Fact]
    public void State_hash_covers_npc_and_transfer_state()
    {
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent());
        var npc = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1));
        var beforeNpc = TestStateHasher.Hash(zone.World);

        using (var write = zone.World.Write<NpcState>(npc))
        {
            var state = write.Value;
            write.Value = state with { RespawnTick = 5 };
        }

        Assert.NotEqual(beforeNpc, TestStateHasher.Hash(zone.World));

        var transferred = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent());
        var player = CoreSystemTestKit.AddPlayer(transferred, 1, new TilePosition(1, 1));
        var beforeTransfer = TestStateHasher.Hash(transferred.World);

        transferred.World.Add(
            player,
            new ZoneTransfer(
                new ZoneId(Guid.Parse("99999999-8888-4777-8666-555555555555")),
                CoreSystemTestKit.WarpMap,
                new TilePosition(5, 5),
                TransferState.Requested
            )
        );

        Assert.NotEqual(beforeTransfer, TestStateHasher.Hash(transferred.World));
    }

    /// <summary>Two fresh runs of the same sixty-tick scenario produce an identical state hash.</summary>
    [Fact]
    public void Sixty_tick_scenario_is_reproducible()
    {
        var first = RunScenario();
        var second = RunScenario();

        Assert.NotEqual(ContentHash.Empty, first);
        Assert.Equal(first, second);
    }

    /// <summary>Runs movement, combat, experience, and death for sixty deterministic ticks.</summary>
    private static ContentHash RunScenario()
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(5, 0, 0, 1500, 0, 1, 0, 4),
            vitals: new VitalsRules(5, 1, 1),
            progression: new ProgressionRules(100, 150, 20, 3, 100)
        );

        var producer = new TestExperienceProducer();
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules), additional: [producer]);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var npc = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(5, 1));
        producer.Schedule(6, player, 500);

        for (var tick = 0L; tick < 60; tick++)
        {
            if (tick < 3)
            {
                zone.AddCommand(new MoveCommand(player, (uint)tick + 1, 1, MovementMode.Walk));
            }
            else if (tick < 7)
            {
                zone.AddCommand(new PlayerCommand<Attack>(player, (uint)tick + 1, new Attack(npc)));
            }

            zone.RunTick(tick);
        }

        var progression = zone.World.Read<ProgressionState>(player);
        Assert.True(progression.Level > 1);
        Assert.True(progression.StatPoints > 0);
        zone.Spatial.Validate(zone.World);
        return TestStateHasher.Hash(zone.World);
    }

    /// <summary>Finds a system type in the flat plan order.</summary>
    private static int IndexOf(CoreZone zone, Type type)
    {
        for (var i = 0; i < zone.Graph.Systems.Count; i++)
        {
            if (zone.Graph.Systems[i].SystemType == type)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"The system {type.Name} is not part of the plan.");
    }
}
