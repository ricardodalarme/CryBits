using CryBits.Client.Replication;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>The replicated hotbar is applied to the replica.</summary>
public sealed class HotbarReplicaTests
{
    [Fact]
    public void Replica_entity_applies_and_keeps_the_hotbar()
    {
        var potion = new ContentId<ItemDefinition>(Guid.Parse("a1000000-0000-4000-8000-0000000000a1"));
        var world = new ReplicaWorld();

        var entity = Spawn(world, HotbarState.Empty.With(0, new HotbarSlot(potion, SlotType.Inventory)));
        Assert.Equal(potion, entity.Hotbar!.Value[0].Item);

        Assert.True(world.Apply(Update(ReplicaComponentSet.Of(HotbarState.Empty))).Applied);
        Assert.True(entity.Hotbar!.Value[0].IsEmpty);
    }

    private static ReplicaSnapshot Update(ReplicaComponentSet components) =>
        new(
            11,
            2,
            1,
            0,
            keyframe: false,
            spawns: [],
            updates: [new ReplicaUpdate(new WireEntityId(7), components)],
            despawns: []
        );

    private static ReplicaEntity Spawn(ReplicaWorld world, object component)
    {
        var key = SnapshotFactory.NewKey(0x44);
        var spawn = ReplicaSets.Of(new PositionView(default, default, Core.Math.Direction.Down)).With(component);
        Assert.True(
            world
                .Apply(
                    new ReplicaSnapshot(
                        10,
                        1,
                        0,
                        0,
                        keyframe: true,
                        spawns: [new ReplicaSpawn(new WireEntityId(7), key, EntityKind.Player, spawn)],
                        updates: [],
                        despawns: []
                    )
                )
                .Applied
        );
        Assert.True(world.TryGet(key, out var entity));
        return entity;
    }
}
