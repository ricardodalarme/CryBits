using CryBits.Contracts.Movement;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Domain;

/// <summary>
/// Verifies that the party, trade, and snapshot systems join the real zone plan with their declared phases,
/// ordering, and write sets, and that the graph accepts the plan without hazards.
/// </summary>
public sealed class DomainPlanTests
{
    /// <summary>The domain systems form one accepted schedule with no write or read/write hazard.</summary>
    [Fact]
    public void Graph_accepts_the_domain_plan_without_hazards()
    {
        var zone = new DomainZone(DomainTestKit.Content());

        Assert.Empty(zone.Graph.ReadWriteHazards);

        var groundItems = IndexOf(zone, typeof(GroundItemSystem));
        var npcSpawn = IndexOf(zone, typeof(NpcSpawnSystem));
        var party = IndexOf(zone, typeof(PartySystem));
        var trade = IndexOf(zone, typeof(TradeSystem));
        var snapshots = IndexOf(zone, typeof(CharacterSaveSystem));

        Assert.True(groundItems < npcSpawn);
        Assert.True(npcSpawn < party);
        Assert.True(npcSpawn < trade);
        Assert.True(party < trade);

        Assert.Equal(SystemPhase.GlobalDomain, zone.Graph.Systems[party].Phase);
        Assert.Equal(SystemPhase.GlobalDomain, zone.Graph.Systems[trade].Phase);
        Assert.Equal(SystemPhase.Persistence, zone.Graph.Systems[snapshots].Phase);
        Assert.True(snapshots > trade);
    }

    /// <summary>The domain systems declare exactly the components they read and write.</summary>
    [Fact]
    public void Domain_systems_declare_their_component_contracts()
    {
        var zone = new DomainZone(DomainTestKit.Content());

        var trade = zone.Graph.Systems[IndexOf(zone, typeof(TradeSystem))];
        Assert.DoesNotContain(typeof(PartyId), trade.Reads);
        Assert.Contains(typeof(InventoryState), trade.Writes);
        Assert.Contains(typeof(InventoryState), trade.Reads);
        Assert.Contains("rpg.ground_items", trade.RunsAfter);
        Assert.Contains("rpg.npc_spawn", trade.RunsAfter);

        var party = zone.Graph.Systems[IndexOf(zone, typeof(PartySystem))];
        Assert.Empty(party.Writes);
        Assert.Contains(typeof(PlayerProfile), party.Reads);
        Assert.Contains("rpg.ground_items", party.RunsAfter);
        Assert.Contains("rpg.npc_spawn", party.RunsAfter);

        var snapshots = zone.Graph.Systems[IndexOf(zone, typeof(CharacterSaveSystem))];
        Assert.Empty(snapshots.Writes);
        Assert.Contains(typeof(Position), snapshots.Reads);
        Assert.Contains(typeof(PlayerProfile), snapshots.Reads);
        Assert.Contains(typeof(Appearance), snapshots.Reads);
        Assert.Contains(typeof(VitalPools), snapshots.Reads);
        Assert.Contains(typeof(ProgressionState), snapshots.Reads);
        Assert.Contains(typeof(InventoryState), snapshots.Reads);
        Assert.Contains(typeof(EquipmentState), snapshots.Reads);
        Assert.Contains(typeof(HotbarState), snapshots.Reads);
        Assert.Contains(typeof(QuestLog), snapshots.Reads);
        Assert.Contains(typeof(CryBits.Gameplay.Shared.Vitals.CustomVitals), snapshots.Reads);
        Assert.Contains(typeof(CryBits.Gameplay.Shared.Statuses.ActiveStatuses), snapshots.Reads);
    }

    /// <summary>The persistence phase runs the snapshot system after every gameplay phase.</summary>
    [Fact]
    public void Snapshot_extraction_runs_at_the_end_of_the_tick()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var snapshots = IndexOf(zone, typeof(CharacterSaveSystem));

        for (var index = 0; index < zone.Graph.Systems.Count; index++)
        {
            var system = zone.Graph.Systems[index];
            if (system.SystemType == typeof(CharacterSaveSystem))
            {
                Assert.Equal(SystemPhase.Persistence, system.Phase);
                continue;
            }

            Assert.True(
                (int)system.Phase <= (int)SystemPhase.Persistence,
                $"{system.SystemType.Name} runs after the persistence phase.");
        }

        Assert.Equal(zone.Graph.Systems.Count - 1, snapshots);
    }

    /// <summary>Finds a system type in the flat plan order.</summary>
    private static int IndexOf(DomainZone zone, Type type)
    {
        for (var index = 0; index < zone.Graph.Systems.Count; index++)
        {
            if (zone.Graph.Systems[index].SystemType == type)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"The system {type.Name} is not part of the plan.");
    }
}
