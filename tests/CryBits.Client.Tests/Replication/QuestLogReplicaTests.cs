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

/// <summary>The replicated quest log is decoded from its wire body and applied to the replica.</summary>
public sealed class QuestLogReplicaTests
{
    private static readonly ContentId<QuestDefinition> QuestA =
        new(Guid.Parse("a1000000-0000-4000-8000-0000000000a1"));

    private static readonly ContentId<QuestDefinition> QuestB =
        new(Guid.Parse("b2000000-0000-4000-8000-0000000000b2"));

    [Fact]
    public void Quest_log_body_is_decoded_from_the_wire_layout()
    {
        byte[] body = new byte[2 + (QuestLogView.Capacity * 33)];
        BinaryPrimitives.WriteUInt16LittleEndian(body, QuestLogView.Capacity);

        var offset = 2;
        QuestA.Value.TryWriteBytes(body.AsSpan(offset));
        offset += 16;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 2);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 1);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 0);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 0);
        offset += 4;
        body[offset] = 1;
        offset++;

        QuestB.Value.TryWriteBytes(body.AsSpan(offset));
        offset += 16;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 4);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 0);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 0);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset), 0);
        offset += 4;
        body[offset] = 0;

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.QuestLog, body)));

        Assert.NotNull(set.QuestLog);
        Assert.Equal(QuestLogView.Capacity, set.QuestLog!.Entries.Length);
        QuestEntryView first = set.QuestLog[0];
        Assert.Equal(QuestA, first.Quest);
        Assert.Equal(2, first.Kills0);
        Assert.Equal(1, first.Kills1);
        Assert.Equal(0, first.Kills2);
        Assert.Equal(0, first.Kills3);
        Assert.Equal(2, first.Kills(0));
        Assert.Equal(1, first.Kills(1));
        Assert.True(first.Done);
        QuestEntryView second = set.QuestLog[1];
        Assert.Equal(QuestB, second.Quest);
        Assert.Equal(4, second.Kills0);
        Assert.False(second.Done);
        Assert.True(set.QuestLog[2].IsEmpty);
        Assert.False(set.IsEmpty);
    }

    [Fact]
    public void Quest_log_round_trips_through_the_server_body_codec()
    {
        QuestLog log = default(QuestLog)
            .With(0, new QuestEntry(QuestA, 3, 2, 1, 0, Done: false))
            .With(31, new QuestEntry(QuestB, 0, 0, 0, 0, Done: true));

        var buffer = new ArrayBufferWriter<byte>();
        SnapshotComponentBodyCodec.WriteQuestLog(buffer, log);

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.QuestLog, buffer.WrittenSpan.ToArray())));

        Assert.NotNull(set.QuestLog);
        Assert.Equal(QuestA, set.QuestLog![0].Quest);
        Assert.Equal(3, set.QuestLog[0].Kills(0));
        Assert.Equal(2, set.QuestLog[0].Kills(1));
        Assert.Equal(1, set.QuestLog[0].Kills(2));
        Assert.Equal(0, set.QuestLog[0].Kills(3));
        Assert.False(set.QuestLog[0].Done);
        Assert.Equal(QuestB, set.QuestLog[31].Quest);
        Assert.True(set.QuestLog[31].Done);
        Assert.True(set.QuestLog[1].IsEmpty);
    }

    [Fact]
    public void Malformed_quest_log_bodies_are_dropped()
    {
        byte[] wrongLength = new byte[10];
        byte[] wrongCount = new byte[2 + (QuestLogView.Capacity * 33)];
        BinaryPrimitives.WriteUInt16LittleEndian(wrongCount, QuestLogView.Capacity - 1);

        ReplicaComponentSet shortSet = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.QuestLog, wrongLength)));
        ReplicaComponentSet countSet = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.QuestLog, wrongCount)));

        Assert.Null(shortSet.QuestLog);
        Assert.True(shortSet.IsEmpty);
        Assert.Null(countSet.QuestLog);
        Assert.True(countSet.IsEmpty);
    }

    [Fact]
    public void Replica_entity_applies_and_keeps_the_quest_log()
    {
        EntityKey key = SnapshotFactory.NewKey(0x33);
        QuestLogView first = Decode(QuestA, kills: 1, done: false);
        QuestLogView second = Decode(QuestA, kills: 2, done: true);
        var world = new ReplicaWorld();
        var spawn = new ReplicaComponentSet(Position(), null, null, null) { QuestLog = first };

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
        Assert.Same(first, entity!.QuestLog);

        ReplicaApplyResult updated = world.Apply(new ReplicaSnapshot(
            11,
            2,
            1,
            0,
            keyframe: false,
            spawns: [],
            updates: [new ReplicaUpdate(new WireEntityId(7), new ReplicaComponentSet(null, null, null, null) { QuestLog = second })],
            despawns: []));

        Assert.True(updated.Applied);
        Assert.Same(second, entity.QuestLog);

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
        Assert.Same(second, entity.QuestLog);
    }

    private static PositionView Position() =>
        new(
            new TilePosition(2, 3),
            new WorldPosition(2 * WorldUnits.PerTile, 3 * WorldUnits.PerTile),
            Direction.Down);

    private static QuestLogView Decode(ContentId<QuestDefinition> quest, int kills, bool done)
    {
        QuestLog log = default(QuestLog).With(0, new QuestEntry(quest, kills, 0, 0, 0, done));
        var buffer = new ArrayBufferWriter<byte>();
        SnapshotComponentBodyCodec.WriteQuestLog(buffer, log);
        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.QuestLog, buffer.WrittenSpan.ToArray())));
        return set.QuestLog!;
    }
}
