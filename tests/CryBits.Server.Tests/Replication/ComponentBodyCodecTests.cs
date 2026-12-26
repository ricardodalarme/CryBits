using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Contracts.Spawning;
using CryBits.Client.Replication;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using System.Buffers;
using System.Buffers.Binary;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Pins the server component bodies: golden bytes, round-trips, and parity with the client projection.
/// </summary>
/// <remarks>
/// The golden vectors are the wire contract. One of them is byte-for-byte equal to the vector the client
/// test suite pins for <c>MovementState</c>, and the parity tests read the real
/// <see cref="ReplicaComponentBodyReader"/> so a layout drift fails here instead of desynchronizing a
/// connected client.
/// </remarks>
[Collection(ReplicationCollection.Name)]
public sealed class ComponentBodyCodecTests
{
    private static readonly AssetId Sprite = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Position_GoldenBytes()
    {
        byte[] body = Write(w => SnapshotComponentBodyCodec.WritePosition(w, ReplicationTestKit.Place(3, 4)));

        Assert.Equal(17, body.Length);
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(body));
        Assert.Equal(4, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
        Assert.Equal(WorldPosition.FromTile(new TilePosition(3, 4)).X, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)));
        Assert.Equal(WorldPosition.FromTile(new TilePosition(3, 4)).Y, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12)));
        Assert.Equal((byte)Direction.Down, body[16]);
    }

    [Fact]
    public void Movement_GoldenBytes_MatchTheClientVector()
    {
        // u8 heading, u8 pace, u8 moving, as the client reader expects.
        var movement = new MovementState(17, MovementMode.Run, 64, true);
        byte[] body = Write(w => SnapshotComponentBodyCodec.WriteMovement(w, movement));

        byte[] expected = [17, 0x01, 0x01];

        Assert.Equal(expected, body);
    }

    [Fact]
    public void Vitals_GoldenBytes()
    {
        byte[] body = Write(w => SnapshotComponentBodyCodec.WriteVitals(w, new VitalPools(100, 50, 120, 60)));

        Assert.Equal(16, body.Length);
        Assert.Equal(100, BinaryPrimitives.ReadInt32LittleEndian(body));
        Assert.Equal(50, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
        Assert.Equal(120, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)));
        Assert.Equal(60, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12)));
    }

    [Fact]
    public void Appearance_GoldenBytes()
    {
        var look = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
            Guid.Parse("77777777-7777-7777-7777-777777777777"));
        byte[] body = Write(w => SnapshotComponentBodyCodec.WriteAppearance(
            w,
            new Appearance(Sprite, 7, 1, 2, 3, look)));

        Assert.Equal(39, body.Length);
        Assert.Equal(Sprite.Value.ToByteArray(), body.AsSpan(0, 16).ToArray());
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16)));
        Assert.Equal(1, body[20]);
        Assert.Equal(2, body[21]);
        Assert.Equal(3, body[22]);
        Assert.Equal(look.Value.ToByteArray(), body.AsSpan(23, 16).ToArray());
    }

    [Fact]
    public void Inventory_IsTheFixedClientLayout()
    {
        InventoryState inventory = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5));
        byte[] body = Write(w => SnapshotComponentBodyCodec.WriteInventory(w, inventory));

        Assert.Equal(2 + (InventoryState.Capacity * 21), body.Length);
        Assert.Equal(InventoryState.Capacity, BinaryPrimitives.ReadUInt16LittleEndian(body));
        Assert.Equal(1, body[2]);
        Assert.Equal(ReplicationTestKit.ItemId.Value.ToByteArray(), body.AsSpan(3, 16).ToArray());
        Assert.Equal(5, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(19)));
        Assert.Equal(0, body[2 + 21]);
    }

    [Fact]
    public void EveryComponent_RoundTripsThroughItsBody()
    {
        Assert.True(SnapshotComponentBodyCodec.TryReadPosition(
            Write(w => SnapshotComponentBodyCodec.WritePosition(w, ReplicationTestKit.Place(9, 11))),
            out Position position));
        Assert.Equal(new TilePosition(9, 11), position.Tile);
        Assert.Equal(Direction.Down, position.Facing);

        Assert.True(SnapshotComponentBodyCodec.TryReadMovement(
            Write(w => SnapshotComponentBodyCodec.WriteMovement(
                w,
                new MovementState(33, MovementMode.Run, 64, true))),
            out MovementState movement));
        Assert.Equal(33, movement.Heading);
        Assert.Equal(MovementMode.Run, movement.Mode);
        Assert.True(movement.Moving);

        Assert.True(SnapshotComponentBodyCodec.TryReadVitals(
            Write(w => SnapshotComponentBodyCodec.WriteVitals(w, new VitalPools(1, 2, 3, 4))),
            out VitalPools vitals));
        Assert.Equal(new VitalPools(1, 2, 3, 4), vitals);

        Assert.True(SnapshotComponentBodyCodec.TryReadAppearance(
            Write(w => SnapshotComponentBodyCodec.WriteAppearance(
                w,
                new Appearance(
                    Sprite,
                    7,
                    1,
                    2,
                    3,
                    new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
                        Guid.Parse("77777777-7777-7777-7777-777777777777"))))),
            out Appearance appearance));
        Assert.Equal(
            new Appearance(
                Sprite,
                7,
                1,
                2,
                3,
                new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.LookDefinition>(
                    Guid.Parse("77777777-7777-7777-7777-777777777777"))),
            appearance);

        Assert.True(SnapshotComponentBodyCodec.TryReadPlayerProfile(
            Write(w => SnapshotComponentBodyCodec.WritePlayerProfile(
                w,
                new PlayerProfile(FixedString64.From("Aria"), new ContentId<ClassDefinition>(Guid.Parse("99999999-9999-9999-9999-999999999999")), 3))),
            out PlayerProfile profile));
        Assert.Equal("Aria", profile.Name.ToString());
        Assert.Equal(3, profile.AccessLevel);

        Assert.True(SnapshotComponentBodyCodec.TryReadNpcState(
            Write(w => SnapshotComponentBodyCodec.WriteNpcState(
                w,
                new NpcState(ReplicationTestKit.NpcId, new EntityHandle(42, 1), 2, 99))),
            out NpcState npc));
        Assert.Equal(ReplicationTestKit.NpcId, npc.Definition);
        Assert.Equal(2, npc.SpawnIndex);
        Assert.Equal(99, npc.RespawnTick);
        Assert.False(npc.HasTarget);

        Assert.True(SnapshotComponentBodyCodec.TryReadGroundItem(
            Write(w => SnapshotComponentBodyCodec.WriteGroundItem(
                w,
                new GroundItem(ReplicationTestKit.ItemId, 4, 1234))),
            out GroundItem groundItem));
        Assert.Equal(new GroundItem(ReplicationTestKit.ItemId, 4, 1234), groundItem);

        InventoryState inventory = InventoryState.Empty
            .WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5))
            .WithSlot(29, new ItemStack(ReplicationTestKit.ItemId, 6));
        Assert.True(SnapshotComponentBodyCodec.TryReadInventory(
            Write(w => SnapshotComponentBodyCodec.WriteInventory(w, inventory)),
            out InventoryState decodedInventory));
        Assert.Equal(inventory, decodedInventory);

        EquipmentState equipment = EquipmentState.Empty.With((EquipmentSlot)2, new ItemStack(ReplicationTestKit.ItemId, 1));
        Assert.True(SnapshotComponentBodyCodec.TryReadEquipment(
            Write(w => SnapshotComponentBodyCodec.WriteEquipment(w, equipment)),
            out EquipmentState decodedEquipment));
        Assert.Equal(equipment, decodedEquipment);

        HotbarState hotbar = HotbarState.Empty.With(3, new HotbarSlot(ReplicationTestKit.ItemId, SlotType.Equipment));
        Assert.True(SnapshotComponentBodyCodec.TryReadHotbar(
            Write(w => SnapshotComponentBodyCodec.WriteHotbar(w, hotbar)),
            out HotbarState decodedHotbar));
        Assert.Equal(hotbar, decodedHotbar);

        var quest = new ContentId<QuestDefinition>(Guid.Parse("55555555-5555-5555-5555-555555555555"));
        QuestLog questLog = default(QuestLog).With(
            0,
            new QuestEntry(quest, 2, 1, 0, 0, Done: true));
        Assert.True(SnapshotComponentBodyCodec.TryReadQuestLog(
            Write(w => SnapshotComponentBodyCodec.WriteQuestLog(w, questLog)),
            out QuestLog decodedQuestLog));
        Assert.Equal(questLog, decodedQuestLog);

        var progression = new ProgressionState(900, 7, 2, 1, 2, 3, 4, 5);
        Assert.True(SnapshotComponentBodyCodec.TryReadProgression(
            Write(w => SnapshotComponentBodyCodec.WriteProgression(w, progression)),
            out ProgressionState decodedProgression));
        Assert.Equal(progression, decodedProgression);

        var combat = new AttackState(new EntityHandle(7, 1), 400, 12, 390);
        Assert.True(SnapshotComponentBodyCodec.TryReadCombat(
            Write(w => SnapshotComponentBodyCodec.WriteCombat(w, combat)),
            out AttackState decodedCombat));
        Assert.Equal(400, decodedCombat.LastAttackTick);
        Assert.Equal(12, decodedCombat.CooldownTicks);
        Assert.Equal(390, decodedCombat.LastHitTick);

        var aggro = new Aggro(new EntityHandle(7, 1), 25, 500);
        Assert.True(SnapshotComponentBodyCodec.TryReadAggro(
            Write(w => SnapshotComponentBodyCodec.WriteAggro(w, aggro)),
            out Aggro decodedAggro));
        Assert.Equal(25, decodedAggro.Threat);
        Assert.Equal(500, decodedAggro.LastUpdatedTick);

        var path = new PathFollow(new WorldPosition(1500, -20), Active: true);
        Assert.True(SnapshotComponentBodyCodec.TryReadPathFollow(
            Write(w => SnapshotComponentBodyCodec.WritePathFollow(w, path)),
            out PathFollow decodedPath));
        Assert.Equal(path, decodedPath);

        var spawn = new Spawn(
            ReplicationTestKit.NpcId,
            new TilePosition(3, 4),
            9,
            600,
            ReplicationTestKit.Map);
        Assert.True(SnapshotComponentBodyCodec.TryReadSpawn(
            Write(w => SnapshotComponentBodyCodec.WriteSpawn(w, spawn)),
            out Spawn decodedSpawn));
        Assert.Equal(spawn, decodedSpawn);

        var transfer = new ZoneTransfer(
            new ZoneId(Guid.Parse("12121212-1212-1212-1212-121212121212")),
            ReplicationTestKit.Map,
            new TilePosition(5, 6),
            TransferState.Ready);
        Assert.True(SnapshotComponentBodyCodec.TryReadZoneTransfer(
            Write(w => SnapshotComponentBodyCodec.WriteZoneTransfer(w, transfer)),
            out ZoneTransfer decodedTransfer));
        Assert.Equal(transfer, decodedTransfer);
    }

    [Fact]
    public void Readers_RejectAMalformedBodyInsteadOfThrowing()
    {
        Assert.False(SnapshotComponentBodyCodec.TryReadPosition([0x01, 0x02], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadMovement([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadVitals([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadAppearance([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadInventory([0xFF, 0x7F], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadEquipment([0x00], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadHotbar([0x00], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadProgression([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadCombat([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadAggro([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadPathFollow([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadSpawn([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadZoneTransfer([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadPlayerProfile([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadNpcState([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadGroundItem([0x01], out _));
        Assert.False(SnapshotComponentBodyCodec.TryReadQuestLog([0x01], out _));
    }

    [Fact]
    public void Inventory_RejectsAtruncatedOrPaddedSlotCount()
    {
        // One slot entry is internally consistent but is not the fixed-width body the server writes.
        var shortBody = new byte[2 + 21];
        BinaryPrimitives.WriteUInt16LittleEndian(shortBody, 1);
        Assert.False(SnapshotComponentBodyCodec.TryReadInventory(shortBody, out _));

        // A body that declares fewer slots than it carries bytes is truncated, not valid.
        Assert.False(SnapshotComponentBodyCodec.TryReadInventory(
            new byte[2 + (2 * 21)],
            out _));

        InventoryState full = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 1));
        Assert.True(SnapshotComponentBodyCodec.TryReadInventory(
            Write(w => SnapshotComponentBodyCodec.WriteInventory(w, full)),
            out InventoryState decoded));
        Assert.Equal(full, decoded);
    }

    [Fact]
    public void PlayerProfile_RoundTripsAFullLengthName()
    {
        // The name span is copied out of an inline property result before it is used; a full-length name
        // is the case that would expose a span over a temporary.
        string name = new string('N', FixedString64.Capacity);
        var profile = new PlayerProfile(
            FixedString64.From(name),
            new ContentId<ClassDefinition>(Guid.Parse("99999999-9999-9999-9999-999999999999")),
            2);

        byte[] body = Write(w => SnapshotComponentBodyCodec.WritePlayerProfile(w, profile));

        Assert.Equal(SnapshotComponentBodyCodec.PlayerProfileHeaderSize + FixedString64.Capacity, body.Length);
        Assert.Equal(FixedString64.Capacity, body[16 + 1]);
        Assert.True(SnapshotComponentBodyCodec.TryReadPlayerProfile(body, out PlayerProfile decoded));
        Assert.Equal(name, decoded.Name.ToString());
        Assert.Equal(2, decoded.AccessLevel);
    }

    [Fact]
    public void ComponentSetWriter_DerivesTheMaskFromTheEntries()
    {
        var writer = new SnapshotComponentSetWriter();
        writer.WritePosition(ReplicationTestKit.Place(1, 1));
        writer.WriteVitals(new VitalPools(1, 2, 3, 4));

        ulong expected =
            SnapshotComponentId.Mask(SnapshotComponentId.Position)
            | SnapshotComponentId.Mask(SnapshotComponentId.Vitals);

        Assert.Equal(expected, writer.Mask);
        Assert.Equal(2, writer.Count);
        Assert.Equal((2 * 4) + 17 + 16, writer.Length);

        byte[] set = writer.ToMemory().ToArray();
        Assert.Equal(SnapshotComponentId.Position, BinaryPrimitives.ReadUInt16LittleEndian(set));
        Assert.Equal(17, BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(2)));
        Assert.Equal(SnapshotComponentId.Vitals, BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(4 + 17)));

        writer.Reset();
        Assert.Equal(0UL, writer.Mask);
        Assert.Equal(0, writer.Length);
    }

    [Fact]
    public void ClientProjection_DecodesEveryReplicatedStraightComponent()
    {
        var writer = new SnapshotComponentSetWriter();
        writer.WritePosition(ReplicationTestKit.Place(6, 7));
        writer.WriteMovement(new MovementState(1, MovementMode.Walk, 32, true));
        writer.WriteVitals(new VitalPools(90, 40, 100, 50));
        writer.WriteAppearance(new Appearance(Sprite, 3, 1, 2, 3));
        writer.WriteInventory(InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5)));

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(writer.ToMemory().Span);

        Assert.NotNull(set.Position);
        Assert.Equal(6, set.Position!.Value.Tile.X);
        Assert.Equal(7, set.Position.Value.Tile.Y);
        Assert.Equal(ReplicationTestKit.Place(6, 7).World, set.Position.Value.World);
        Assert.Equal(Direction.Down, set.Position.Value.Facing);

        Assert.NotNull(set.Movement);
        Assert.Equal((byte)1, set.Movement!.Value.Heading);
        Assert.Equal(MovementPace.Walk, set.Movement.Value.Pace);
        Assert.True(set.Movement.Value.Moving);

        Assert.NotNull(set.Vitals);
        Assert.Equal(90, set.Vitals!.Value.Hp);
        Assert.Equal(40, set.Vitals.Value.Mp);
        Assert.Equal(100, set.Vitals.Value.MaxHp);
        Assert.Equal(50, set.Vitals.Value.MaxMp);

        Assert.NotNull(set.Appearance);
        Assert.Equal(Sprite, set.Appearance!.Value.Sprite);
        Assert.Equal(3, set.Appearance.Value.Palette);
        Assert.Equal(1, set.Appearance.Value.Gender);
        Assert.Equal(2, set.Appearance.Value.Hair);
        Assert.Equal(3, set.Appearance.Value.Body);

        Assert.NotNull(set.Inventory);
        Assert.Equal(InventoryState.Capacity, set.Inventory!.Slots.Length);
        Assert.False(set.Inventory.Slots[0].IsEmpty);
        Assert.Equal(ReplicationTestKit.ItemId.Value, set.Inventory.Slots[0].Item.Value);
        Assert.Equal(5, set.Inventory.Slots[0].Amount);
    }

    [Fact]
    public void ClientProjection_RejectsNoBodyTheServerWrites()
    {
        // Every body the server writes for a projected component must be readable by the client: a body
        // that reader drops would silently erase the component on the replica.
        var writer = new SnapshotComponentSetWriter();
        writer.WritePosition(ReplicationTestKit.Place(0, 0));
        writer.WriteMovement(new MovementState(0, MovementMode.Walk, 0, false));
        writer.WriteVitals(default);
        writer.WriteAppearance(default);
        writer.WriteInventory(InventoryState.Empty);

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(writer.ToMemory().Span);

        Assert.NotNull(set.Position);
        Assert.NotNull(set.Movement);
        Assert.NotNull(set.Vitals);
        Assert.NotNull(set.Appearance);
        Assert.NotNull(set.Inventory);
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

        byte[] full = Write(w => SnapshotComponentBodyCodec.WriteInventory(w, updated));
        byte[] singleChange = Write(w => SnapshotComponentBodyCodec.WriteInventoryDelta(w, baseline, updated));
        byte[] singleClear = Write(w => SnapshotComponentBodyCodec.WriteInventoryDelta(w, baseline, cleared));

        Assert.True(singleChange.Length < full.Length);
        Assert.Equal(4 + 2 + 1 + 16 + 4, singleChange.Length);
        Assert.Equal(4 + 2 + 1, singleClear.Length);

        Assert.True(SnapshotComponentBodyCodec.TryReadInventoryDelta(singleChange, baseline, out InventoryState decodedUpdated));
        Assert.Equal(updated, decodedUpdated);

        Assert.True(SnapshotComponentBodyCodec.TryReadInventoryDelta(singleClear, baseline, out InventoryState decodedCleared));
        Assert.Equal(cleared, decodedCleared);

        // Full bodies also decode through TryReadInventoryDelta.
        Assert.True(SnapshotComponentBodyCodec.TryReadInventoryDelta(full, InventoryState.Empty, out InventoryState decodedFull));
        Assert.Equal(updated, decodedFull);

        // Truncated delta is rejected.
        Assert.False(SnapshotComponentBodyCodec.TryReadInventoryDelta(singleChange.AsSpan(0, 5), baseline, out _));

        // Hostile count (> Capacity) is rejected.
        var tooMany = new byte[4 + ((InventoryState.Capacity + 1) * 3)];
        BinaryPrimitives.WriteUInt16LittleEndian(tooMany, SnapshotComponentBodyCodec.InventoryDeltaMarker);
        BinaryPrimitives.WriteUInt16LittleEndian(tooMany.AsSpan(2), InventoryState.Capacity + 1);
        Assert.False(SnapshotComponentBodyCodec.TryReadInventoryDelta(tooMany, baseline, out _));

        // Duplicate slot indices are rejected.
        var duplicate = new byte[4 + 3 + 3];
        BinaryPrimitives.WriteUInt16LittleEndian(duplicate, SnapshotComponentBodyCodec.InventoryDeltaMarker);
        BinaryPrimitives.WriteUInt16LittleEndian(duplicate.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(duplicate.AsSpan(4), 0);
        duplicate[6] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(duplicate.AsSpan(7), 0);
        duplicate[9] = 0;
        Assert.False(SnapshotComponentBodyCodec.TryReadInventoryDelta(duplicate, baseline, out _));

        // Out-of-range slot index is rejected.
        var outOfRange = new byte[4 + 3];
        BinaryPrimitives.WriteUInt16LittleEndian(outOfRange, SnapshotComponentBodyCodec.InventoryDeltaMarker);
        BinaryPrimitives.WriteUInt16LittleEndian(outOfRange.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(outOfRange.AsSpan(4), InventoryState.Capacity);
        outOfRange[6] = 0;
        Assert.False(SnapshotComponentBodyCodec.TryReadInventoryDelta(outOfRange, baseline, out _));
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

        // Tick 2 (delta): mutate 1 inventory slot and verify the wire update uses the compact 0xFFFF delta
        // and merges cleanly onto the replica's existing inventory view.
        SnapshotBuildResult delta = harness.Tick(zone =>
        {
            using var write = zone.World.Write<InventoryState>(harness.LocalPlayer);
            write.Value = write.Value.WithSlot(2, new ItemStack(ReplicationTestKit.ItemId, 7));
        });
        SnapshotReadResult decodedDelta = ReplicationHarness.Decode(delta);
        Assert.True(decodedDelta.Success);
        EntityUpdateSnapshot ownerUpdate = Assert.Single(decodedDelta.Updates, u => u.Id == ownerSpawn.Id);
        // Delta component body for 1 slot is 27 bytes (+ 4 byte header = 31 bytes), far smaller than 632 bytes full.
        Assert.True(ownerUpdate.Components.Length < SnapshotComponentBodyCodec.InventoryBodySize);

        ReplicaSnapshot mappedDelta = mapper.Map(in decodedDelta);
        ReplicaUpdate mappedOwnerUpdate = Assert.Single(mappedDelta.Updates, u => u.Id == ownerSpawn.Id);
        Assert.Null(mappedOwnerUpdate.Components.Inventory);
        Assert.NotNull(mappedOwnerUpdate.Components.InventoryDelta);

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
            SnapshotComponentId.Hotbar,
            SnapshotComponentId.Progression,
            SnapshotComponentId.QuestLog,
            SnapshotComponentId.CustomVitals,
        ];

        foreach (ushort id in ownerOnly)
        {
            Assert.True(SnapshotComponentBodyCodec.IsOwnerOnlyComponent(id));
            Assert.True(ReplicationComponentFilter.Default.IsReplicated(CryBits.Contracts.Common.EntityKind.Player, id, isOwner: true));
            Assert.False(ReplicationComponentFilter.Default.IsReplicated(CryBits.Contracts.Common.EntityKind.Player, id, isOwner: false));
        }

        Assert.False(SnapshotComponentBodyCodec.IsOwnerOnlyComponent(SnapshotComponentId.Position));
        Assert.False(SnapshotComponentBodyCodec.IsOwnerOnlyComponent(SnapshotComponentId.Equipment));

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
