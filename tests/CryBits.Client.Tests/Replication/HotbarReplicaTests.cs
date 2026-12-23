using CryBits.Contracts.Events;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Client.Replication;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication;

namespace CryBits.Client.Tests.Replication;

/// <summary>The replicated hotbar is decoded from its wire body and applied to the replica.</summary>
public sealed class HotbarReplicaTests
{
    private static readonly ContentId<ItemDefinition> Potion =
        new(Guid.Parse("a1000000-0000-4000-8000-0000000000a1"));

    private static readonly ContentId<ItemDefinition> Sword =
        new(Guid.Parse("b2000000-0000-4000-8000-0000000000b2"));

    [Fact]
    public void Hotbar_body_is_decoded_from_the_wire_layout()
    {
        byte[] body = new byte[2 + (HotbarView.Capacity * 18)];
        BinaryPrimitives.WriteUInt16LittleEndian(body, HotbarView.Capacity);

        var offset = 2;
        body[offset] = 1;
        Potion.Value.TryWriteBytes(body.AsSpan(offset + 1));
        body[offset + 17] = (byte)HotbarSlotType.Inventory;
        offset += 18;

        body[offset] = 1;
        Sword.Value.TryWriteBytes(body.AsSpan(offset + 1));
        body[offset + 17] = (byte)HotbarSlotType.Equipment;
        offset += 18;

        // A later empty slot carries arbitrary bytes; presence is what decides emptiness.
        body[offset] = 0;
        Potion.Value.TryWriteBytes(body.AsSpan(offset + 1));
        body[offset + 17] = (byte)HotbarSlotType.Hotbar;

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, body)));

        Assert.NotNull(set.Hotbar);
        Assert.Equal(HotbarView.Capacity, set.Hotbar!.Slots.Length);
        HotbarSlotView first = set.Hotbar[0];
        Assert.Equal(Potion, first.Item);
        Assert.Equal(HotbarSlotType.Inventory, first.Type);
        Assert.False(first.IsEmpty);
        HotbarSlotView second = set.Hotbar[1];
        Assert.Equal(Sword, second.Item);
        Assert.Equal(HotbarSlotType.Equipment, second.Type);
        Assert.True(set.Hotbar[2].IsEmpty);
        Assert.True(set.Hotbar[9].IsEmpty);
        Assert.Equal(2, set.Hotbar.UsedSlotCount);
        Assert.False(set.IsEmpty);
    }

    [Fact]
    public void Hotbar_round_trips_through_the_server_body_codec()
    {
        HotbarState hotbar = HotbarState.Empty
            .With(0, new HotbarSlot(Potion, SlotType.Inventory))
            .With(9, new HotbarSlot(Sword, SlotType.Equipment));

        var buffer = new ArrayBufferWriter<byte>();
        SnapshotComponentBodyCodec.WriteHotbar(buffer, hotbar);

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, buffer.WrittenSpan.ToArray())));

        Assert.NotNull(set.Hotbar);
        Assert.Equal(Potion, set.Hotbar![0].Item);
        Assert.Equal(HotbarSlotType.Inventory, set.Hotbar[0].Type);
        Assert.Equal(Sword, set.Hotbar[9].Item);
        Assert.Equal(HotbarSlotType.Equipment, set.Hotbar[9].Type);
        Assert.True(set.Hotbar[5].IsEmpty);
    }

    [Fact]
    public void Malformed_hotbar_bodies_are_dropped()
    {
        byte[] wrongLength = new byte[10];
        byte[] wrongCount = new byte[2 + (HotbarView.Capacity * 18)];
        BinaryPrimitives.WriteUInt16LittleEndian(wrongCount, HotbarView.Capacity - 1);
        byte[] wrongType = new byte[2 + (HotbarView.Capacity * 18)];
        BinaryPrimitives.WriteUInt16LittleEndian(wrongType, HotbarView.Capacity);
        wrongType[2] = 1;
        wrongType[2 + 17] = 0xff;

        ReplicaComponentSet shortSet = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, wrongLength)));
        ReplicaComponentSet countSet = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, wrongCount)));
        ReplicaComponentSet typeSet = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, wrongType)));

        Assert.Null(shortSet.Hotbar);
        Assert.True(shortSet.IsEmpty);
        Assert.Null(countSet.Hotbar);
        Assert.True(countSet.IsEmpty);
        Assert.Null(typeSet.Hotbar);
        Assert.True(typeSet.IsEmpty);
    }

    [Fact]
    public void Replica_entity_applies_and_keeps_the_hotbar()
    {
        EntityKey key = SnapshotFactory.NewKey(0x44);
        HotbarView first = Decode(0, Potion, SlotType.Inventory);
        HotbarView second = Decode(0, Sword, SlotType.Equipment);
        var world = new ReplicaWorld();
        var spawn = new ReplicaComponentSet(Position(), null, null, null) { Hotbar = first };

        ReplicaApplyResult spawned = world.Apply(new ReplicaSnapshot(
            10,
            1,
            0,
            0,
            keyframe: true,
            spawns: [new ReplicaSpawn(new WireEntityId(7), key, EntityKind.Player, spawn)],
            updates: [],
            despawns: []));

        Assert.True(spawned.Applied);
        Assert.True(world.TryGet(key, out ReplicaEntity? entity));
        Assert.Same(first, entity!.Hotbar);

        ReplicaApplyResult updated = world.Apply(new ReplicaSnapshot(
            11,
            2,
            1,
            0,
            keyframe: false,
            spawns: [],
            updates: [new ReplicaUpdate(new WireEntityId(7), new ReplicaComponentSet(null, null, null, null) { Hotbar = second })],
            despawns: []));

        Assert.True(updated.Applied);
        Assert.Same(second, entity.Hotbar);

        ReplicaApplyResult untouched = world.Apply(new ReplicaSnapshot(
            12,
            3,
            2,
            0,
            keyframe: false,
            spawns: [],
            updates: [new ReplicaUpdate(new WireEntityId(7), new ReplicaComponentSet(Position(), null, null, null))],
            despawns: []));

        Assert.True(untouched.Applied);
        Assert.Same(second, entity.Hotbar);
    }

    private static PositionView Position() =>
        new(
            new TilePosition(2, 3),
            new WorldPosition(2 * WorldUnits.PerTile, 3 * WorldUnits.PerTile),
            Direction.Down);

    private static HotbarView Decode(int slot, ContentId<ItemDefinition> item, SlotType type)
    {
        HotbarState hotbar = HotbarState.Empty.With(slot, new HotbarSlot(item, type));
        var buffer = new ArrayBufferWriter<byte>();
        SnapshotComponentBodyCodec.WriteHotbar(buffer, hotbar);
        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Hotbar, buffer.WrittenSpan.ToArray())));
        return set.Hotbar!;
    }
}
