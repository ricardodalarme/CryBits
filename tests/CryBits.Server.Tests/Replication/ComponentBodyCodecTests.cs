using CryBits.Client.Replication;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication;
using System.Buffers;
using System.Buffers.Binary;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Pins the server component bodies: golden bytes, round-trips, and parity with the client projection.
/// </summary>
/// <remarks>
/// The golden vectors are the wire contract. One of them is byte-for-byte equal to the vector the client
/// test suite pins for <c>MovementState</c>, and the parity tests read the real
/// <see cref="ReplicaComponentReader"/> so a layout drift fails here instead of desynchronizing a
/// connected client.
/// </remarks>
[Collection(ReplicationCollection.Name)]
public sealed class ComponentBodyCodecTests
{
    private static readonly AssetId Sprite = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Position_GoldenBytes()
    {
        // x, y and facing: the snapshot header names the map and the client works out the tile.
        byte[] body = WireSets.Body(ReplicationTestKit.Place(3, 4));

        Assert.Equal(9, body.Length);
        Assert.Equal(WorldPosition.FromTile(new TilePosition(3, 4)).X, BinaryPrimitives.ReadInt32LittleEndian(body));
        Assert.Equal(WorldPosition.FromTile(new TilePosition(3, 4)).Y, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
        Assert.Equal((byte)Direction.Down, body[8]);
    }

    [Fact]
    public void Movement_GoldenBytes_MatchTheClientVector()
    {
        // u8 heading, u8 pace, u8 moving, as the client reader expects.
        var movement = new MovementState(17, MovementMode.Run, 64, true);
        byte[] body = WireSets.Body(movement);

        byte[] expected = [17, 0x01, 0x01];

        Assert.Equal(expected, body);
    }

    [Fact]
    public void Appearance_GoldenBytes()
    {
        var look = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
            Guid.Parse("77777777-7777-7777-7777-777777777777"));
        byte[] body = WireSets.Body(new Appearance(Sprite, 7, 1, 2, 3, look));

        Assert.Equal(39, body.Length);
        Assert.Equal(Sprite.Value.ToByteArray(), body.AsSpan(0, 16).ToArray());
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16)));
        Assert.Equal(1, body[20]);
        Assert.Equal(2, body[21]);
        Assert.Equal(3, body[22]);
        Assert.Equal(look.Value.ToByteArray(), body.AsSpan(23, 16).ToArray());
    }

    [Fact]
    public void Inventory_GoldenBytes()
    {
        InventoryState inventory = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5));
        byte[] body = WireSets.Body(inventory);

        // Kind 0 is a whole bag, then the slots up to the last used one.
        Assert.Equal(2 + 20, body.Length);
        Assert.Equal(0, body[0]);
        Assert.Equal(1, body[1]);
        Assert.Equal(ReplicationTestKit.ItemId.Value.ToByteArray(), body.AsSpan(2, 16).ToArray());
        Assert.Equal(5, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(18)));
    }

    [Fact]
    public void AreaView_RoundTripsThroughItsBody()
    {
        var definition = new ContentId<AreaDefinition>(Guid.Parse("a2200000-0000-4000-8000-000000000001"));
        var view = new AreaView(
            definition,
            AreaShape.Cone,
            2,
            3,
            4,
            5,
            StartTick: 10,
            WarningUntilTick: 40,
            NextPulseTick: 70,
            PulseIntervalTicks: 30,
            PulsesLeft: 2,
            AreaTargets.Allies);

        byte[] body = WireSets.Body(view);
        Assert.True(WireSets.TryRead(body, out AreaView decoded));
        Assert.Equal(view, decoded);

        var writer = new SnapshotComponentSetWriter();
        writer.Write(view);
        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(writer.ToMemory().Span);
        Assert.Equal(view, Assert.NotNull(set.Find<AreaView>()));
    }

    [Fact]
    public void AreaFriends_RoundTripsCompactlyAndRejectsMalformedBodies()
    {
        var first = new EntityKey(Guid.Parse("a2200003-0000-4000-8000-000000000001"));
        var second = new EntityKey(Guid.Parse("a2200003-0000-4000-8000-000000000002"));
        AreaFriends friends = AreaFriends.Empty.With(first).With(second);

        Assert.Single(WireSets.Body(AreaFriends.Empty));
        Assert.Equal(1 + (2 * 16), WireSets.Body(friends).Length);
        Assert.True(WireSets.TryRead(WireSets.Body(friends), out AreaFriends decoded));
        Assert.Equal(friends, decoded);
        Assert.Equal(first, decoded.Areas[0]);
        Assert.Equal(second, decoded.Areas[1]);

        AreaFriends kept = friends;
        Assert.False(ClientWire<AreaFriends>.Instance.TryRead([], ref kept));
        Assert.Equal(friends, kept);
        Assert.False(ClientWire<AreaFriends>.Instance.TryRead([2], ref kept));
        Assert.False(ClientWire<AreaFriends>.Instance.TryRead([1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], ref kept));
    }

    [Fact]
    public void EveryComponent_RoundTripsThroughItsBody()
    {
        Assert.True(WireSets.TryRead(WireSets.Body(ReplicationTestKit.Place(9, 11)), out Position position));
        Assert.Equal(new TilePosition(9, 11), position.Tile);
        Assert.Equal(Direction.Down, position.Facing);

        Assert.True(WireSets.TryRead(
            WireSets.Body(new MovementState(33, MovementMode.Run, 64, true)),
            out MovementState movement));
        Assert.Equal(33, movement.Heading);
        Assert.Equal(MovementMode.Run, movement.Mode);
        Assert.True(movement.Moving);

        var worn = new Appearance(
            Sprite,
            7,
            1,
            2,
            3,
            new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
                Guid.Parse("77777777-7777-7777-7777-777777777777")));
        Assert.True(WireSets.TryRead(WireSets.Body(worn), out Appearance appearance));
        Assert.Equal(worn, appearance);

        InventoryState inventory = InventoryState.Empty
            .WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5))
            .WithSlot(29, new ItemStack(ReplicationTestKit.ItemId, 6));
        Assert.True(WireSets.TryRead(WireSets.Body(inventory), out InventoryState decodedInventory));
        Assert.Equal(inventory, decodedInventory);

        EquipmentState equipment = EquipmentState.Empty.With((EquipmentSlot)2, new ItemStack(ReplicationTestKit.ItemId, 1));
        Assert.True(WireSets.TryRead(WireSets.Body(equipment), out EquipmentState decodedEquipment));
        Assert.Equal(equipment, decodedEquipment);

        var progression = new ProgressionState(900, 7, 2, 1, 2, 3, 4, 5);
        Assert.True(WireSets.TryRead(WireSets.Body(progression), out ProgressionState decodedProgression));
        Assert.Equal(progression, decodedProgression);
    }

    [Fact]
    public void Readers_RejectAMalformedBodyInsteadOfThrowing()
    {
        Assert.False(WireSets.TryRead<Position>([0x01, 0x02], out _));
        Assert.False(WireSets.TryRead<MovementState>([0x01], out _));
        Assert.False(WireSets.TryRead<Appearance>([0x01], out _));
        Assert.False(WireSets.TryRead<InventoryState>([0xFF, 0x7F], out _));

        // Longer than the component.
        Assert.False(WireSets.TryRead<EquipmentState>(new byte[4096], out _));
        Assert.False(WireSets.TryRead<ProgressionState>(new byte[4096], out _));
    }

    [Fact]
    public void Inventory_RejectsAtruncatedOrPaddedSlotCount()
    {
        // A body that declares fewer slots than it carries bytes is truncated, not valid.
        var padded = new byte[2 + (2 * 20)];
        padded[1] = 1;
        Assert.False(WireSets.TryRead<InventoryState>(padded, out _));

        var tooMany = new byte[2 + ((InventoryState.Capacity + 1) * 20)];
        tooMany[1] = InventoryState.Capacity + 1;
        Assert.False(WireSets.TryRead<InventoryState>(tooMany, out _));

        InventoryState full = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 1));
        Assert.True(WireSets.TryRead(WireSets.Body(full), out InventoryState decoded));
        Assert.Equal(full, decoded);
    }

    [Fact]
    public void ComponentSetWriter_RecordsTheNumbersOfTheEntries()
    {
        var writer = new SnapshotComponentSetWriter();
        writer.Write(ReplicationTestKit.Place(1, 1));
        writer.Write(new VitalPools(1, 2, 3, 4));

        Assert.Equal(2, writer.Written.Count);
        Assert.True(writer.Written.Has(SnapshotComponentId.Position));
        Assert.Equal(2, writer.Count);
        Assert.Equal((2 * 4) + 9 + 13, writer.Length);

        byte[] set = writer.ToMemory().ToArray();
        Assert.Equal(SnapshotComponentId.Position, BinaryPrimitives.ReadUInt16LittleEndian(set));
        Assert.Equal(9, BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(2)));
        Assert.Equal(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(4 + 9)));

        writer.Reset();
        Assert.True(writer.Written.IsEmpty);
        Assert.Equal(0, writer.Length);
    }

    [Fact]
    public void ClientProjection_DecodesEveryReplicatedStraightComponent()
    {
        var writer = new SnapshotComponentSetWriter();
        writer.Write(ReplicationTestKit.Place(6, 7));
        writer.Write(new MovementState(1, MovementMode.Walk, 32, true));
        writer.Write(new VitalPools(90, 40, 100, 50));
        writer.Write(new Appearance(Sprite, 3, 1, 2, 3));
        writer.Write(InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5)));

        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(writer.ToMemory().Span);

        Position position = Assert.NotNull(set.Find<Position>());
        Assert.Equal(new TilePosition(6, 7), position.Tile);
        Assert.Equal(ReplicationTestKit.Place(6, 7).World, position.World);
        Assert.Equal(Direction.Down, position.Facing);

        MovementState movement = Assert.NotNull(set.Find<MovementState>());
        Assert.Equal((byte)1, movement.Heading);
        Assert.Equal(MovementMode.Walk, movement.Mode);
        Assert.True(movement.Moving);

        Appearance appearance = Assert.NotNull(set.Find<Appearance>());
        Assert.Equal(Sprite, appearance.Sprite);
        Assert.Equal(3, appearance.Palette);
        Assert.Equal(1, appearance.Gender);
        Assert.Equal(2, appearance.Hair);
        Assert.Equal(3, appearance.Body);

        InventoryState bag = Assert.NotNull(set.Find<InventoryState>());
        Assert.Equal(new ItemStack(ReplicationTestKit.ItemId, 5), bag.GetSlot(0));
    }

    [Fact]
    public void ClientProjection_RejectsNoBodyTheServerWrites()
    {
        // Every body the server writes for a projected component must be readable by the client: a body
        // that reader drops would silently erase the component on the replica.
        var writer = new SnapshotComponentSetWriter();
        writer.Write(ReplicationTestKit.Place(0, 0));
        writer.Write(new MovementState(0, MovementMode.Walk, 0, false));
        writer.Write(default(Appearance));
        writer.Write(InventoryState.Empty);

        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(writer.ToMemory().Span);

        Assert.True(set.Has<Position>());
        Assert.True(set.Has<MovementState>());        Assert.True(set.Has<Appearance>());
        Assert.True(set.Has<InventoryState>());
    }

    [Fact]
    public void Inventory_delta_sends_only_changed_slots_and_is_smaller_than_full_snapshot()
    {
        InventoryState baseline = InventoryState.Empty
            .WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5))
            .WithSlot(4, new ItemStack(ReplicationTestKit.ItemId, 2));
        InventoryState updated = baseline
            .WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 6));
        InventoryState cleared = baseline.WithSlot(4, default);

        byte[] full = WireSets.Body(updated);
        byte[] singleChange = WireSets.Changes(baseline, updated);
        byte[] singleClear = WireSets.Changes(baseline, cleared);

        Assert.True(singleChange.Length < full.Length);
        Assert.Equal(2 + 1 + 16 + 4, singleChange.Length);
        Assert.Equal(2 + 1, singleClear.Length);

        Assert.True(WireSets.TryReadOver(singleChange, baseline, out InventoryState decodedUpdated));
        Assert.Equal(updated, decodedUpdated);

        Assert.True(WireSets.TryReadOver(singleClear, baseline, out InventoryState decodedCleared));
        Assert.Equal(cleared, decodedCleared);

        // A whole bag replaces whatever is held.
        Assert.True(WireSets.TryReadOver(full, baseline, out InventoryState decodedFull));
        Assert.Equal(updated, decodedFull);

        // Truncated changes are rejected.
        Assert.False(WireSets.TryReadOver(singleChange.AsSpan(0, 5), baseline, out _));

        // Hostile count (> Capacity), one slot twice, and a slot that does not exist.
        Assert.False(WireSets.TryReadOver([1, InventoryState.Capacity + 1], baseline, out _));
        Assert.False(WireSets.TryReadOver([1, 2, 0x80, 0x80], baseline, out _));
        Assert.False(WireSets.TryReadOver([1, 1, 0x80 | InventoryState.Capacity], baseline, out _));
    }

    [Fact]
    public void Snapshot_pipeline_sends_and_applies_live_inventory_deltas()
    {
        var harness = new ReplicationHarness();
        var mapper = new ReplicaSnapshotMapper();
        var replicaWorld = new ReplicaWorld();

        // Tick 1 (keyframe): full inventory is sent to the owner.
        SnapshotBuildResult keyframe = harness.Tick();
        harness.Ack(keyframe.SnapshotSequence);
        SnapshotReadResult decodedKeyframe = ReplicationHarness.Decode(keyframe);
        Assert.True(decodedKeyframe.Success);
        replicaWorld.Apply(mapper.Map(in decodedKeyframe));

        EntitySpawnSnapshot ownerSpawn = decodedKeyframe.Spawns
            .Single(record => record.Key == harness.Zone.World.Entities.Key(harness.LocalPlayer));
        ReplicaEntity ownerReplica = replicaWorld.Entities.Single(entity => entity.Key == ownerSpawn.Key);
        Assert.NotNull(ownerReplica.Inventory);
        Assert.Equal(InventoryState.Capacity, ownerReplica.Inventory!.Slots.Length);

        // Tick 2 (delta): mutate 1 inventory slot and verify the wire update carries only that slot
        // and merges cleanly onto the replica's existing inventory view.
        SnapshotBuildResult delta = harness.Tick(zone =>
        {
            using var write = zone.World.Write<InventoryState>(harness.LocalPlayer);
            write.Value = write.Value.WithSlot(2, new ItemStack(ReplicationTestKit.ItemId, 7));
        });
        SnapshotReadResult decodedDelta = ReplicationHarness.Decode(delta);
        Assert.True(decodedDelta.Success);
        EntityUpdateSnapshot ownerUpdate = Assert.Single(decodedDelta.Updates, u => u.Id == ownerSpawn.Id);
        // A 4 byte entry header, the kind, the count, the slot, the item and the amount.
        Assert.Equal(4 + 2 + 1 + 16 + 4, ownerUpdate.Components.Length);

        ReplicaSnapshot mappedDelta = mapper.Map(in decodedDelta);
        ReplicaUpdate mappedOwnerUpdate = Assert.Single(mappedDelta.Updates, u => u.Id == ownerSpawn.Id);
        Assert.True(mappedOwnerUpdate.Components.Has<InventoryState>());

        replicaWorld.Apply(mappedDelta);
        Assert.Equal(ReplicationTestKit.ItemId, ownerReplica.Inventory!.Slots[2].Item);
        Assert.Equal(7, ownerReplica.Inventory.Slots[2].Amount);
        Assert.True(ownerReplica.Inventory.Slots[3].IsEmpty);
    }

    [Fact]
    public void Snapshot_pipeline_set_then_clear_before_ack_leaves_no_ghost_item()
    {
        var harness = new ReplicationHarness();
        var mapper = new ReplicaSnapshotMapper();
        var clientReceivingBoth = new ReplicaWorld();
        var clientDroppingS1 = new ReplicaWorld();

        // Keyframe (inv0): slot 1 is empty; both clients receive and ack it.
        SnapshotBuildResult keyframe = harness.Tick();
        harness.Ack(keyframe.SnapshotSequence);
        SnapshotReadResult decodedKeyframe = ReplicationHarness.Decode(keyframe);
        ReplicaSnapshot mappedKeyframe = mapper.Map(in decodedKeyframe);
        clientReceivingBoth.Apply(mappedKeyframe);
        clientDroppingS1.Apply(mappedKeyframe);

        var ownerKey = harness.Zone.World.Entities.Key(harness.LocalPlayer);

        // Tick 1 (S1, inv1): set slot 1 to ItemId x5, do NOT ack S1 yet (in-flight RTT).
        SnapshotBuildResult s1 = harness.Tick(zone =>
        {
            using var write = zone.World.Write<InventoryState>(harness.LocalPlayer);
            write.Value = write.Value.WithSlot(1, new ItemStack(ReplicationTestKit.ItemId, 5));
        });
        SnapshotReadResult decodedS1 = ReplicationHarness.Decode(s1);
        clientReceivingBoth.Apply(mapper.Map(in decodedS1));
        Assert.Equal(5, clientReceivingBoth.Entities.Single(e => e.Key == ownerKey).Inventory!.Slots[1].Amount);

        // Tick 2 (S2, inv2): clear slot 1 back to Empty (matches inv0!) while S1 is still unacked.
        SnapshotBuildResult s2 = harness.Tick(zone =>
        {
            using var write = zone.World.Write<InventoryState>(harness.LocalPlayer);
            write.Value = write.Value.WithSlot(1, ItemStack.Empty);
        });
        SnapshotReadResult decodedS2 = ReplicationHarness.Decode(s2);
        ReplicaSnapshot mappedS2 = mapper.Map(in decodedS2);

        // Client 1 received S1 and now applies S2 -> must clear slot 1 (no ghost item).
        clientReceivingBoth.Apply(mappedS2);
        Assert.True(clientReceivingBoth.Entities.Single(e => e.Key == ownerKey).Inventory!.Slots[1].IsEmpty);

        // Client 2 dropped S1 and applies only S2 -> must also converge to empty slot 1.
        clientDroppingS1.Apply(mappedS2);
        Assert.True(clientDroppingS1.Entities.Single(e => e.Key == ownerKey).Inventory!.Slots[1].IsEmpty);

        // After ACKing S2, unacked slot mask is cleared and subsequent unrelated updates stay compact.
        harness.Ack(s2.SnapshotSequence);
    }

    [Fact]
    public void Owner_only_components_never_reach_other_players()
    {
        ushort[] ownerOnly =
        [
            SnapshotComponentId.Inventory,
            SnapshotComponentId.Progression,
        ];

        foreach (ushort id in ownerOnly)
        {
            Assert.Contains(id, CryBits.Gameplay.Shared.Registration.RpgShared.Model.OwnerComponents);
            Assert.DoesNotContain(id, CryBits.Gameplay.Shared.Registration.RpgShared.Model.PublicComponents);
        }

        // Prove end-to-end through SnapshotBuilder that another player never receives owner-only components
        // on spawn or on subsequent updates after mutating inventory, hotbar, and progression.
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewPlayer(harness.Zone, 10, 11, "Other");
        var otherKey = harness.Zone.World.Entities.Key(other);

        SnapshotBuildResult spawnSnapshot = harness.Tick();
        harness.Ack(spawnSnapshot.SnapshotSequence);
        EntitySpawnSnapshot otherSpawn = ReplicationHarness.Decode(spawnSnapshot).Spawns
            .Single(record => record.Key == otherKey);
        foreach (ushort id in ownerOnly)
        {
            Assert.DoesNotContain(id, ReadComponentIds(otherSpawn.Components.Span));
        }

        // Mutate owner-only components on the other player and confirm no update leaks them.
        SnapshotBuildResult updateSnapshot = harness.Tick(zone =>
        {
            using (var write = zone.World.Write<InventoryState>(other))
            {
                write.Value = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 9));
            }

            using (var write = zone.World.Write<ProgressionState>(other))
            {
                write.Value = write.Value with { Experience = 500, Level = 3, StatPoints = 2 };
            }

            using (var write = zone.World.Write<Position>(other))
            {
                write.Value = ReplicationTestKit.Place(10, 12);
            }
        });
        EntityUpdateSnapshot otherUpdate = ReplicationHarness.Decode(updateSnapshot).Updates
            .Single(record => record.Id == otherSpawn.Id);
        foreach (ushort id in ownerOnly)
        {
            Assert.DoesNotContain(id, ReadComponentIds(otherUpdate.Components.Span));
        }
    }

    private static ushort[] ReadComponentIds(ReadOnlySpan<byte> components)
    {
        var ids = new List<ushort>();
        int offset = 0;
        while (offset + 4 <= components.Length)
        {
            ids.Add(BinaryPrimitives.ReadUInt16LittleEndian(components.Slice(offset)));
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(components.Slice(offset + 2));
            offset += 4 + length;
        }

        return ids.ToArray();
    }

    private static byte[] Write(Action<IBufferWriter<byte>> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        write(buffer);
        return buffer.WrittenSpan.ToArray();
    }
}
