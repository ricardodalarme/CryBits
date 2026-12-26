using CryBits.Contracts.Characters;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Quests;
using CryBits.Simulation.Party;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using ProgressionComponent = CryBits.Contracts.Progression.ProgressionState;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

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
        var quests = default(QuestLog).With(
            0,
            new QuestEntry(
                new ContentId<QuestDefinition>(Guid.Parse("77777777-1111-4111-8111-111111111111")),
                2,
                1,
                0,
                0,
                Done: true));
        var handle = DomainTestKit.AddPlayer(world, 1, inventory, equipment, hotbar);
        Overwrite(world, handle, quests);

        var tile = new TilePosition(3, 4);
        var position = new Position(DomainTestKit.Map, tile.ToWorldCenter(), Direction.Left);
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
        Assert.Equal(CoreSystemTestKit.Zone, snapshot.Zone);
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
        Assert.Equal(quests, snapshot.Quests);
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

    /// <summary>A missing position, vitals, progression, inventory, or equipment is an invariant failure.</summary>
    [Theory]
    [InlineData(ComponentId.Position)]
    [InlineData(ComponentId.Vitals)]
    [InlineData(ComponentId.Progression)]
    [InlineData(ComponentId.Inventory)]
    [InlineData(ComponentId.Equipment)]
    [InlineData(ComponentId.Hotbar)]
    [InlineData(ComponentId.QuestLog)]
    [InlineData(ComponentId.Appearance)]
    public void Each_required_component_is_an_invariant_failure(int componentId)
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(sink, diagnostics: diagnostics);
        var handle = DomainTestKit.AddPlayer(world, 1);
        var key = world.Entities.Key(handle);

        Assert.True(RemoveComponent(world, handle, componentId));

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        Assert.Empty(sink.Snapshots);
        Assert.True(system.IsDegraded(key));
        Assert.Equal(1, system.InvariantViolationCount);
        Assert.Contains((ushort)componentId, diagnostics.Missing);
        Assert.False(system.TryGetLastKnownGood(key, out _));
    }

    /// <summary>An absent zone transfer is optional: the snapshot reports no pending transfer.</summary>
    [Fact]
    public void An_absent_zone_transfer_is_optional()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        var handle = DomainTestKit.AddPlayer(world, 1);

        Assert.True(world.Remove<ZoneTransfer>(handle));

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        var snapshot = Assert.Single(sink.Snapshots);
        Assert.False(snapshot.HasPendingTransfer);
        Assert.Equal(default, snapshot.Transfer);
        Assert.False(system.IsDegraded(world.Entities.Key(handle)));
        Assert.Equal(0, system.InvariantViolationCount);
    }

    /// <summary>Two identical worlds produce identical snapshots at the same tick.</summary>
    [Fact]
    public void Snapshot_extraction_is_deterministic()
    {
        var content = DomainTestKit.Content();
        var first = Extract(content);
        var second = Extract(content);

        Assert.Equal(first.Key, second.Key);
        Assert.Equal(first.Zone, second.Zone);
        Assert.Equal(first.Tick, second.Tick);
        Assert.Equal(first.ContentRevision, second.ContentRevision);
        Assert.Equal(first.ContentSchemaVersion, second.ContentSchemaVersion);
        Assert.Equal(first.SchemaVersion, second.SchemaVersion);
        Assert.Equal(first.Position, second.Position);
        Assert.Equal(first.Profile, second.Profile);
        Assert.Equal(first.Appearance, second.Appearance);
        Assert.Equal(first.Vitals, second.Vitals);
        Assert.Equal(first.Progression, second.Progression);
        Assert.Equal(first.Inventory, second.Inventory);
        Assert.Equal(first.Equipment, second.Equipment);
        Assert.Equal(first.Hotbar, second.Hotbar);
        Assert.Equal(first.Quests, second.Quests);
        Assert.Equal(first.Party, second.Party);
        Assert.Equal(first.Transfer, second.Transfer);
    }

    /// <summary>More than the old 128-player bound keeps tracking and evicts a despawned row.</summary>
    [Fact]
    public void Tracking_survives_129_players_and_evicts_a_despawned_row()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(sink, diagnostics: diagnostics);

        EntityHandle first = default;
        for (var key = 1; key <= 129; key++)
        {
            var handle = DomainTestKit.AddPlayer(world, key);
            if (key == 1)
            {
                first = handle;
            }
        }

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        Assert.Equal(129, sink.Snapshots.Count);
        Assert.Equal(129, system.TrackedCount);
        Assert.Equal(0, system.TrackingExhaustedCount);
        Assert.Equal(0, diagnostics.TrackingExhaustedReports);

        Assert.True(world.Destroy(first));
        var second = DomainTestKit.Context(world, content, 2);
        system.Execute(in second);

        Assert.Equal(128, system.TrackedCount);
        Assert.Equal(257, sink.Snapshots.Count);
    }

    /// <summary>A rejected enqueue marks the character degraded and retries on the next tick.</summary>
    [Fact]
    public void A_rejected_enqueue_is_counted_and_retried()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink { Accept = false };
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(sink, diagnostics: diagnostics);
        var handle = DomainTestKit.AddPlayer(world, 1);
        var key = world.Entities.Key(handle);

        var first = DomainTestKit.Context(world, content, 1);
        system.Execute(in first);

        Assert.Empty(sink.Snapshots);
        Assert.Equal(1, system.RejectedSnapshotCount);
        Assert.Equal(1, diagnostics.Rejected);
        Assert.True(system.IsDegraded(key));

        sink.Accept = true;
        var second = DomainTestKit.Context(world, content, 2);
        system.Execute(in second);

        Assert.Single(sink.Snapshots);
        Assert.False(system.IsDegraded(key));
        Assert.Equal(1, system.RejectedSnapshotCount);
    }

    /// <summary>A refusal reported after a staged accept marks the row degraded and retries on the next run.</summary>
    [Fact]
    public void A_deferred_refusal_marks_the_character_degraded_and_retries()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(sink, diagnostics: diagnostics);
        var handle = DomainTestKit.AddPlayer(world, 1);
        var key = world.Entities.Key(handle);
        var zone = DomainTestKit.Context(world, content, 1).Random.Zone;

        var first = DomainTestKit.Context(world, content, 1);
        system.Execute(in first);
        Assert.Single(sink.Snapshots);

        // The staged enqueue returned true, so the row was marked clean; the commit was then refused.
        sink.Accept = false;
        sink.Refuse(key, handle, zone);

        var second = DomainTestKit.Context(world, content, 2);
        system.Execute(in second);

        Assert.Equal(2, system.RejectedSnapshotCount);
        Assert.Equal(2, diagnostics.Rejected);
        Assert.True(system.IsDegraded(key));
        Assert.Equal(2, sink.Attempts);
        Assert.Single(sink.Snapshots);

        sink.Accept = true;
        var third = DomainTestKit.Context(world, content, 3);
        system.Execute(in third);

        Assert.Equal(2, sink.Snapshots.Count);
        Assert.Equal(3, sink.Attempts);
        Assert.False(system.IsDegraded(key));
        Assert.Equal(0, system.DegradedCount);
    }

    /// <summary>A deferred refusal is drained only by the snapshot system of the zone that recorded it.</summary>
    [Fact]
    public void A_deferred_refusal_is_only_taken_by_the_snapshot_system_of_its_zone()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(sink, diagnostics: diagnostics);
        var handle = DomainTestKit.AddPlayer(world, 1);
        var key = world.Entities.Key(handle);
        var zoneA = CoreSystemTestKit.Zone;
        var zoneB = new ZoneId(Guid.Parse("b2b2b2b2-b2b2-4b2b-8b2b-b2b2b2b2b2b2"));

        var first = DomainTestKit.Context(world, content, 1, zoneA);
        system.Execute(in first);
        Assert.Single(sink.Snapshots);

        sink.Refuse(key, handle, zoneB);

        var otherZone = DomainTestKit.Context(world, content, 2, zoneA);
        system.Execute(in otherZone);
        Assert.Equal(0, system.RejectedSnapshotCount);
        Assert.Equal(0, diagnostics.Rejected);

        var ownZone = DomainTestKit.Context(world, content, 3, zoneB);
        system.Execute(in ownZone);
        Assert.Equal(1, system.RejectedSnapshotCount);
        Assert.Equal(1, diagnostics.Rejected);
    }

    /// <summary>A stale or foreign deferred refusal never marks a live replacement row degraded.</summary>
    [Fact]
    public void A_deferred_refusal_for_a_dead_or_reused_entity_does_not_mark_a_live_row_degraded()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var diagnostics = new RecordingSnapshotDiagnostics();
        var system = new CharacterSnapshotSystem(
            sink,
            options: new CharacterSnapshotOptions(saveCadenceTicks: 100),
            diagnostics: diagnostics);
        var zone = CoreSystemTestKit.Zone;
        var original = DomainTestKit.AddPlayer(world, 1);
        var originalKey = world.Entities.Key(original);

        var first = DomainTestKit.Context(world, content, 1, zone);
        system.Execute(in first);
        Assert.Single(sink.Snapshots);

        Assert.True(world.Destroy(original));

        // The replacement reuses the slot index with a new generation and key.
        var replacement = DomainTestKit.AddPlayer(world, 2);
        Assert.Equal(original.Index, replacement.Index);
        var replacementKey = world.Entities.Key(replacement);

        var second = DomainTestKit.Context(world, content, 2, zone);
        system.Execute(in second);
        Assert.False(system.IsDegraded(replacementKey));

        // A refusal for the destroyed original must not degrade or overwrite the live row.
        sink.Refuse(originalKey, original, zone);
        var third = DomainTestKit.Context(world, content, 3, zone);
        system.Execute(in third);
        Assert.False(system.IsDegraded(replacementKey));
        Assert.Single(sink.Snapshots);

        // A refusal whose key does not match the live handle must not touch the row either.
        sink.Refuse(DomainTestKit.Key(99), replacement, zone);
        var fourth = DomainTestKit.Context(world, content, 4, zone);
        system.Execute(in fourth);
        Assert.False(system.IsDegraded(replacementKey));
        Assert.Single(sink.Snapshots);
        Assert.Equal(0, system.DegradedCount);
    }

    /// <summary>The save cadence suppresses an unchanged save but a dirty snapshot is saved immediately.</summary>
    [Fact]
    public void The_save_cadence_suppresses_unchanged_saves()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(
            sink,
            options: new CharacterSnapshotOptions(saveCadenceTicks: 2));
        var handle = DomainTestKit.AddPlayer(world, 1, DomainTestKit.Inventory((InventoryTestKit.Gold, 1)));

        var first = DomainTestKit.Context(world, content, 1);
        system.Execute(in first);
        Assert.Single(sink.Snapshots);

        var second = DomainTestKit.Context(world, content, 2);
        system.Execute(in second);
        Assert.Single(sink.Snapshots);

        // A changed inventory is saved even though the cadence has not elapsed.
        using (var write = world.Write<InventoryState>(handle))
        {
            write.Value = write.Value.WithSlot(0, new ItemStack(InventoryTestKit.Gold, 2));
        }

        var third = DomainTestKit.Context(world, content, 3);
        system.Execute(in third);
        Assert.Equal(2, sink.Snapshots.Count);
        Assert.Equal(2, sink.Snapshots[1].Inventory.GetSlot(0).Amount);
    }

    /// <summary>An unchanged snapshot is saved again when the cadence elapses.</summary>
    [Fact]
    public void The_save_cadence_saves_an_unchanged_character_when_due()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(
            sink,
            options: new CharacterSnapshotOptions(saveCadenceTicks: 3));
        DomainTestKit.AddPlayer(world, 1);

        foreach (var tick in new long[] { 1, 2, 3, 4 })
        {
            var context = DomainTestKit.Context(world, content, tick);
            system.Execute(in context);
        }

        Assert.Equal(2, sink.Snapshots.Count);
        Assert.Equal(1, sink.Snapshots[0].Tick.Value);
        Assert.Equal(4, sink.Snapshots[1].Tick.Value);
    }

    /// <summary>Requiring the party query makes an omitted party port a construction error.</summary>
    [Fact]
    public void Requiring_the_party_query_rejects_omission()
    {
        var options = new CharacterSnapshotOptions(requirePartyQuery: true);

        Assert.Throws<ArgumentNullException>(() => new CharacterSnapshotSystem(
            new RecordingSnapshotSink(),
            options: options));

        var system = new CharacterSnapshotSystem(
            new RecordingSnapshotSink(),
            DomainTestKit.NewPartyRegistry().Registry,
            options);

        Assert.True(system.Options.RequirePartyQuery);
    }

    /// <summary>Extracts one snapshot from an identical fixture world.</summary>
    private static CharacterSnapshot Extract(CryBits.Content.Catalogs.ContentSnapshot content)
    {
        var world = DomainTestKit.NewWorld(content);
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        DomainTestKit.AddPlayer(world, 1, DomainTestKit.Inventory((InventoryTestKit.Gold, 4)));

        var context = DomainTestKit.Context(world, content, 5);
        system.Execute(in context);

        return Assert.Single(sink.Snapshots);
    }

    /// <summary>Removes one required component by identity.</summary>
    private static bool RemoveComponent(World world, EntityHandle handle, int componentId) =>
        componentId switch
        {
            ComponentId.Position => world.Remove<Position>(handle),
            ComponentId.Appearance => world.Remove<Appearance>(handle),
            ComponentId.Vitals => world.Remove<VitalsComponent>(handle),
            ComponentId.Progression => world.Remove<ProgressionComponent>(handle),
            ComponentId.Inventory => world.Remove<InventoryState>(handle),
            ComponentId.Equipment => world.Remove<EquipmentState>(handle),
            ComponentId.Hotbar => world.Remove<HotbarState>(handle),
            ComponentId.QuestLog => world.Remove<QuestLog>(handle),
            _ => throw new ArgumentOutOfRangeException(nameof(componentId), componentId, "Unknown component."),
        };

    /// <summary>Overwrites one registered component of a fixture entity.</summary>
    private static void Overwrite<T>(World world, EntityHandle handle, T value)
        where T : unmanaged
    {
        using var write = world.Write<T>(handle);
        write.Value = value;
    }
}
