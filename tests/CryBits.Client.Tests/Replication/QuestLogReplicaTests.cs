using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>The replicated quest log is applied to the replica.</summary>
public sealed class QuestLogReplicaTests
{
    [Fact]
    public void Replica_entity_applies_and_keeps_the_quest_log()
    {
        var quest = new ContentId<QuestDefinition>(Guid.Parse("b2000000-0000-4000-8000-0000000000b2"));
        var world = new ReplicaWorld();

        var entity = Spawn(world, default(QuestLog).With(1, new QuestEntry(quest, 2, 1, 0, 0, Done: true)));

        Assert.Equal(quest, entity.QuestLog[1].Quest);
        Assert.Equal(2, entity.QuestLog[1].Kills(0));
        Assert.True(entity.QuestLog[1].Done);
        Assert.True(entity.QuestLog[0].Quest.IsEmpty);
    }

    private static ReplicaSnapshot Update(ReplicaComponentSet components) =>
        new(11, 2, 1, 0, keyframe: false, spawns: [], updates: [new ReplicaUpdate(new WireEntityId(7), components)], despawns: []);

    private static ReplicaEntity Spawn(ReplicaWorld world, object component)
    {
        EntityKey key = SnapshotFactory.NewKey(0x44);
        var spawn = ReplicaComponentSet.Empty with
        {
            Position = new PositionView(default, default, CryBits.Core.Math.Direction.Down),
            Components = [component],
        };
        Assert.True(world.Apply(new ReplicaSnapshot(
            10, 1, 0, 0, keyframe: true,
            spawns: [new ReplicaSpawn(new WireEntityId(7), key, EntityKind.Player, spawn)],
            updates: [], despawns: [])).Applied);
        Assert.True(world.TryGet(key, out ReplicaEntity? entity));
        return entity!;
    }
}
