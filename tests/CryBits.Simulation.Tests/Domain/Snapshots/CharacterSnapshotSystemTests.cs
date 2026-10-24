using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Domain.Snapshots;

/// <summary>
/// Covers the character snapshot extraction: component round-trip, content and schema identity, the sink
/// enqueue, the missing-component invariant failure, and the retained last known good snapshot.
/// </summary>
public sealed class CharacterSnapshotSystemTests
{
    /// <summary>Every extracted field round-trips the component it came from.</summary>
    [Fact]
    public void Snapshot_round_trips_every_component()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);

        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 7), (InventoryTestKit.Sword, 1));
        var equipment = EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1));
        var hotbar = HotbarState.Empty.With(0, new HotbarSlot(InventoryTestKit.Elixir, SlotType.Inventory));
        var handle = DomainTestKit.AddPlayer(world, 1, inventory, equipment, hotbar);

        var tile = new TilePosition(3, 4);
        var position = new Position(DomainTestKit.Map, tile, MovementKernel.TileCenter(tile), Direction.Left);
        var profile = new PlayerProfile(
            CryBits.Core.Collections.FixedString64.From("Snapshot"),
            InventoryTestKit.HeroClass,
            AccessLevel: 2);
        var appearance = new Appearance(new AssetId(Guid.Parse("55555555-6666-4777-8888-999999999999")), 3, 1, 2, 3);
        var vitals = new VitalsComponent(42, 11, 100, 50);
        var progression = new ProgressionComponent(1234, 5, 6, 1, 2, 3, 4, 5);
        var transfer = new ZoneTransfer(
            new ZoneId(Guid.Parse("99999999-8888-4777-8666-555555555555")),
            CoreSystemTestKit.WarpMap,
            new TilePosition(6, 6),
            TransferState.Requested);

        Overwrite(world, handle, position);
        Overwrite(world, handle, profile);
        Overwrite(world, handle, appearance);
        Overwrite(world, handle, vitals);
        Overwrite(world, handle, progression);
        Overwrite(world, handle, transfer);

        var context = DomainTestKit.Context(world, content, 7);
        system.Execute(in context);

        var snapshot = Assert.Single(sink.Snapshots);
        Assert.Equal(world.Entities.Key(handle), snapshot.Key);
        Assert.Equal(handle, snapshot.Handle);
        Assert.Equal(new Tick(7), snapshot.Tick);
        Assert.Equal(content.Revision, snapshot.ContentRevision);
        Assert.Equal(content.SchemaVersion, snapshot.ContentSchemaVersion);
        Assert.Equal(CharacterSnapshot.CurrentSchemaVersion, snapshot.SchemaVersion);
        Assert.Equal(position, snapshot.Position);
        Assert.Equal(profile, snapshot.Profile);
        Assert.Equal(appearance, snapshot.Appearance);
        Assert.Equal(vitals, snapshot.Vitals);
        Assert.Equal(progression, snapshot.Progression);
        Assert.Equal(inventory, snapshot.Inventory);
        Assert.Equal(equipment, snapshot.Equipment);
        Assert.Equal(hotbar, snapshot.Hotbar);
        Assert.True(snapshot.HasPendingTransfer);
        Assert.Equal(transfer, snapshot.Transfer);
        Assert.Equal(PartyId.Empty, snapshot.Party);
    }

    /// <summary>The snapshot carries the party identity the query resolves.</summary>
    [Fact]
    public void Snapshot_carries_the_party_identity()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var party = DomainTestKit.NewPartyRegistry().Registry;
        var player = DomainTestKit.AddPlayer(world, 1);

        Assert.True(party.TryInvite(DomainTestKit.At(0), DomainTestKit.Key(1), DomainTestKit.Key(2), out _));
        Assert.True(party.TryAccept(DomainTestKit.At(1), DomainTestKit.Key(1), DomainTestKit.Key(2), out _));
        Assert.True(party.TryGetParty(DomainTestKit.Key(1), out var view));

        var system = new CharacterSnapshotSystem(sink, party);
        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        var snapshot = Assert.Single(sink.Snapshots);
        Assert.Equal(view.Id, snapshot.Party);
        Assert.Equal(player, snapshot.Handle);
    }

    /// <summary>A missing required component is an invariant failure: no enqueue, degraded, last good kept.</summary>
    [Fact]
    public void A_missing_required_component_is_an_invariant_failure()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        var handle = DomainTestKit.AddPlayer(world, 1, DomainTestKit.Inventory((InventoryTestKit.Gold, 3)));
        var key = world.Entities.Key(handle);

        var first = DomainTestKit.Context(world, content, 1);
        system.Execute(in first);
        Assert.Single(sink.Snapshots);
        Assert.False(system.IsDegraded(key));

        var saved = sink.Snapshots[0];
        Assert.True(world.Remove<HotbarState>(handle));

        var second = DomainTestKit.Context(world, content, 2);
        system.Execute(in second);

        // The broken tick is not saved, the last known good is retained, and the session is degraded.
        Assert.Single(sink.Snapshots);
        Assert.True(system.IsDegraded(key));
        Assert.Equal(1, system.DegradedCount);
        Assert.True(system.TryGetLastKnownGood(key, out var lastGood));
        Assert.Equal(saved.Inventory, lastGood.Inventory);
        Assert.Equal(saved.Tick, lastGood.Tick);

        Assert.True(world.Add(handle, HotbarState.Empty));

        var third = DomainTestKit.Context(world, content, 3);
        system.Execute(in third);

        Assert.Equal(2, sink.Snapshots.Count);
        Assert.False(system.IsDegraded(key));
        Assert.Equal(0, system.DegradedCount);
        Assert.Equal(3, sink.Snapshots[1].Tick.Value);
    }

    /// <summary>A player that never owned a hotbar is degraded and has no last known good value.</summary>
    [Fact]
    public void A_degraded_character_without_history_has_no_last_known_good()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        var handle = DomainTestKit.AddPlayer(world, 1);
        var key = world.Entities.Key(handle);

        Assert.True(world.Remove<Appearance>(handle));

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        Assert.Empty(sink.Snapshots);
        Assert.True(system.IsDegraded(key));
        Assert.False(system.TryGetLastKnownGood(key, out _));
    }

    /// <summary>Every execution enqueues one snapshot per healthy player.</summary>
    [Fact]
    public void Every_tick_enqueues_one_snapshot_per_player()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);

        DomainTestKit.AddPlayer(world, 1);
        DomainTestKit.AddPlayer(world, 2);

        for (var tick = 1; tick <= 3; tick++)
        {
            var context = DomainTestKit.Context(world, content, tick);
            system.Execute(in context);
        }

        Assert.Equal(6, sink.Snapshots.Count);
        Assert.Equal(3, sink.Snapshots.Count(snapshot => snapshot.Key.Equals(DomainTestKit.Key(1))));
        Assert.Equal(3, sink.Snapshots.Count(snapshot => snapshot.Key.Equals(DomainTestKit.Key(2))));
    }

    /// <summary>Overwrites one registered component of a fixture entity.</summary>
    private static void Overwrite<T>(World world, EntityHandle handle, T value)
        where T : unmanaged
    {
        using var write = world.Write<T>(handle);
        write.Value = value;
    }
}
