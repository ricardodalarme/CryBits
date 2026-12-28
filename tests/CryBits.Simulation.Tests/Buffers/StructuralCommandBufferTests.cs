using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>
/// Verifies the structural command buffer: cross-kind insertion order, application through the world write
/// API, rejection facts, and the drain contract.
/// </summary>
public sealed class StructuralCommandBufferTests
{
    /// <summary>Commands of every kind are applied in the order they were queued.</summary>
    [Fact]
    public void Commands_are_applied_in_insertion_order_across_kinds()
    {
        var world = BufferTestKit.NewWorld();
        var existing = world.Create(BufferTestKit.Key(1));
        world.Changes.Clear();
        var buffer = new StructuralCommandBuffer();

        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(2)));
        buffer.AddComponent(new AddComponentCommand<VitalPools>(existing, new VitalPools(1, 2, 3, 4)));
        buffer.RemoveComponent(
            new RemoveComponentCommand(
                existing,
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>()
            )
        );
        buffer.Destroy(new DestroyEntityCommand(existing));
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(3)));

        Assert.Equal(5, buffer.Count);

        buffer.Apply(world);

        var changes = world.Changes.StructuralChanges;
        Assert.Equal(5, changes.Length);
        Assert.Equal(StructuralChangeKind.Spawned, changes[0].Kind);
        Assert.Equal(StructuralChangeKind.ComponentAdded, changes[1].Kind);
        Assert.Equal(StructuralChangeKind.ComponentRemoved, changes[2].Kind);
        Assert.Equal(StructuralChangeKind.Despawned, changes[3].Kind);
        Assert.Equal(StructuralChangeKind.Spawned, changes[4].Kind);
        Assert.Equal(BufferTestKit.Key(2), changes[0].Key);
        Assert.Equal(existing, changes[1].Entity);
        Assert.Equal(existing, changes[2].Entity);
        Assert.Equal(existing, changes[3].Entity);
        Assert.Equal(BufferTestKit.Key(3), changes[4].Key);
        Assert.True(buffer.Rejections.IsEmpty);
    }

    /// <summary>An applied add goes through the world write API: signature, column, and change set agree.</summary>
    [Fact]
    public void An_added_component_updates_the_signature_and_the_change_set()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Changes.Clear();
        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<VitalPools>(handle, new VitalPools(5, 6, 7, 8)));

        buffer.Apply(world);

        Assert.True(world.Has<VitalPools>(handle));
        Assert.True(
            world
                .Entities.Signature(handle)
                .Has(Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>())
        );
        Assert.Equal(5, world.Read<VitalPools>(handle).Hp);
        Assert.Equal(1, world.Changes.StructuralChanges.Length);
        Assert.Equal(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>(),
            world.Changes.StructuralChanges[0].ComponentId
        );

        using (var writer = world.Write<VitalPools>(handle))
        {
            writer.Value = new VitalPools(9, 6, 7, 8);
        }

        Assert.Equal(9, world.Read<VitalPools>(handle).Hp);
        Assert.Equal(1UL, world.Revision);
        Assert.Equal(1, world.Changes.DirtyCount);
        Assert.True(
            world
                .Changes.ComponentMask((int)handle.Index)
                .Has(Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>())
        );
    }

    /// <summary>A removed component clears the signature bit and records the structural removal.</summary>
    [Fact]
    public void A_removed_component_clears_the_signature()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Add(handle, new VitalPools(1, 1, 1, 1));
        world.Changes.Clear();

        var buffer = new StructuralCommandBuffer();
        buffer.RemoveComponent(
            new RemoveComponentCommand(
                handle,
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>()
            )
        );
        buffer.Apply(world);

        Assert.False(world.Has<VitalPools>(handle));
        Assert.False(
            world
                .Entities.Signature(handle)
                .Has(Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>())
        );
        Assert.Equal(1, world.Changes.StructuralChanges.Length);
        Assert.Equal(StructuralChangeKind.ComponentRemoved, world.Changes.StructuralChanges[0].Kind);
        Assert.True(buffer.Rejections.IsEmpty);
    }

    /// <summary>A stale handle is recorded as a fact and never thrown.</summary>
    [Fact]
    public void A_dead_handle_is_recorded_not_thrown()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Destroy(handle);

        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<VitalPools>(handle, new VitalPools(1, 2, 3, 4)));
        buffer.RemoveComponent(
            new RemoveComponentCommand(
                handle,
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>()
            )
        );
        buffer.Destroy(new DestroyEntityCommand(handle));

        buffer.Apply(world);

        var rejections = buffer.Rejections;
        Assert.Equal(3, rejections.Length);

        for (var i = 0; i < rejections.Length; i++)
        {
            Assert.Equal(StructuralCommandRejectionReason.DeadEntity, rejections[i].Reason);
            Assert.Equal(handle, rejections[i].Handle);
            Assert.Equal(i, rejections[i].Sequence);
        }
    }

    /// <summary>A duplicate component is recorded and the original value is left untouched.</summary>
    [Fact]
    public void A_duplicate_component_is_recorded()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Add(handle, new VitalPools(1, 1, 1, 1));

        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<VitalPools>(handle, new VitalPools(9, 9, 9, 9)));
        buffer.Apply(world);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandKind.AddComponent, rejection.Command);
        Assert.Equal(StructuralCommandRejectionReason.DuplicateComponent, rejection.Reason);
        Assert.Equal(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>(),
            rejection.ComponentId
        );
        Assert.Equal(1, world.Read<VitalPools>(handle).Hp);
    }

    /// <summary>A component type the world never registered is recorded as unknown.</summary>
    [Fact]
    public void An_unknown_component_type_is_recorded()
    {
        var world = new World();
        var handle = world.Create(BufferTestKit.Key(1));

        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<BufferPing>(handle, new BufferPing(7)));
        buffer.Apply(world);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandRejectionReason.UnknownComponent, rejection.Reason);
        Assert.True(world.Entities.Signature(handle).IsEmpty);
    }

    /// <summary>A removal of a component the entity does not own is recorded as missing.</summary>
    [Fact]
    public void A_missing_component_is_recorded()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));

        var buffer = new StructuralCommandBuffer();
        buffer.RemoveComponent(
            new RemoveComponentCommand(
                handle,
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>()
            )
        );
        buffer.Apply(world);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandRejectionReason.MissingComponent, rejection.Reason);
    }

    /// <summary>An identity neither the engine nor the world knows is recorded.</summary>
    [Fact]
    public void An_unsupported_component_identity_is_recorded()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Add(handle, new BufferPing(3));

        var buffer = new StructuralCommandBuffer();
        buffer.RemoveComponent(new RemoveComponentCommand(handle, 250));
        buffer.Apply(world);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandRejectionReason.UnsupportedComponent, rejection.Reason);
        Assert.True(world.Has<BufferPing>(handle));
    }

    /// <summary>A component the engine does not publish is removed like any other.</summary>
    [Fact]
    public void A_registered_component_outside_the_catalog_is_removed_by_identity()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Add(handle, new BufferPing(3));

        var buffer = new StructuralCommandBuffer();
        buffer.RemoveComponent(new RemoveComponentCommand(handle, world.Components.Get<BufferPing>().Id));
        buffer.Apply(world);

        Assert.Empty(buffer.Rejections.ToArray());
        Assert.False(world.Has<BufferPing>(handle));
    }

    /// <summary>An empty spawn key is recorded instead of throwing out of the boundary.</summary>
    [Fact]
    public void An_empty_spawn_key_is_recorded()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();

        buffer.Spawn(new SpawnEntityCommand(EntityKey.Empty));
        buffer.Apply(world);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandKind.Spawn, rejection.Command);
        Assert.Equal(StructuralCommandRejectionReason.EmptyKey, rejection.Reason);
        Assert.Equal(0, world.Entities.AliveCount);
    }

    /// <summary>
    /// A destroy followed by a spawn inside one batch reuses the slot; a stale add that still addresses the
    /// old handle is rejected and leaves the new entity untouched.
    /// </summary>
    [Fact]
    public void An_entity_spawned_in_the_batch_is_not_mutated_by_a_stale_handle()
    {
        var world = BufferTestKit.NewWorld();
        var stale = world.Create(BufferTestKit.Key(1));

        var buffer = new StructuralCommandBuffer();
        buffer.Destroy(new DestroyEntityCommand(stale));
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(2)));
        buffer.AddComponent(new AddComponentCommand<VitalPools>(stale, new VitalPools(1, 1, 1, 1)));
        buffer.Apply(world);

        var replacement = FindByKey(world, BufferTestKit.Key(2));
        Assert.False(replacement.IsNone);
        Assert.Equal(BufferTestKit.Key(2), world.Entities.Key(replacement));
        Assert.NotEqual(stale, replacement);
        Assert.False(world.Has<VitalPools>(replacement));

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandRejectionReason.DeadEntity, rejection.Reason);
        Assert.Equal(2, rejection.Sequence);
    }

    /// <summary>A command that is applied once is never applied again by a later boundary.</summary>
    [Fact]
    public void Apply_drains_the_batch()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(1)));
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(2)));

        buffer.Apply(world);
        buffer.Apply(world);

        Assert.Equal(0, buffer.Count);
        Assert.Equal(2, world.Entities.AliveCount);
    }

    /// <summary>Clear discards pending commands and recorded rejections.</summary>
    [Fact]
    public void Clear_discards_pending_commands()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(1)));
        buffer.Destroy(new DestroyEntityCommand(EntityHandle.None));
        buffer.Apply(world);
        Assert.False(buffer.Rejections.IsEmpty);

        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(2)));
        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.True(buffer.Rejections.IsEmpty);

        buffer.Apply(world);

        Assert.Equal(1, world.Entities.AliveCount);
    }

    /// <summary>Rejection facts accumulate across applies until an explicit clear.</summary>
    [Fact]
    public void Rejections_accumulate_across_batches_until_cleared()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        world.Add(handle, new VitalPools(1, 1, 1, 1));
        var buffer = new StructuralCommandBuffer();

        buffer.Destroy(new DestroyEntityCommand(EntityHandle.None));
        buffer.Apply(world);
        Assert.Single(buffer.Rejections.ToArray());

        buffer.AddComponent(new AddComponentCommand<VitalPools>(handle, new VitalPools(9, 9, 9, 9)));
        buffer.Apply(world);

        var rejections = buffer.Rejections;
        Assert.Equal(2, rejections.Length);
        Assert.Equal(StructuralCommandRejectionReason.DeadEntity, rejections[0].Reason);
        Assert.Equal(StructuralCommandRejectionReason.DuplicateComponent, rejections[1].Reason);
        Assert.Equal(handle, rejections[1].Handle);

        buffer.ClearRejections();

        Assert.True(buffer.Rejections.IsEmpty);
    }

    /// <summary>Clearing the facts of the previous tick does not discard the commands of the current one.</summary>
    [Fact]
    public void ClearRejections_keeps_pending_commands()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();
        buffer.Destroy(new DestroyEntityCommand(EntityHandle.None));
        buffer.Apply(world);
        Assert.Single(buffer.Rejections.ToArray());

        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(1)));
        buffer.ClearRejections();

        Assert.Equal(1, buffer.Count);
        Assert.True(buffer.Rejections.IsEmpty);

        buffer.Apply(world);

        Assert.Equal(1, world.Entities.AliveCount);
    }

    /// <summary>Two spawns of the same key in one batch create one entity and one rejection fact.</summary>
    [Fact]
    public void A_duplicate_spawn_key_in_one_batch_is_recorded()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();

        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(7)));
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(8)));
        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(7)));
        buffer.Apply(world);

        Assert.Equal(2, world.Entities.AliveCount);

        var rejection = Assert.Single(buffer.Rejections.ToArray());
        Assert.Equal(StructuralCommandKind.Spawn, rejection.Command);
        Assert.Equal(StructuralCommandRejectionReason.DuplicateKey, rejection.Reason);
        Assert.Equal(BufferTestKit.Key(7), rejection.Key);
        Assert.Equal(2, rejection.Sequence);
    }

    /// <summary>Every published component identity has a removal route in the buffer.</summary>
    [Fact]
    public void Every_catalog_identity_has_a_removal_route()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        var buffer = new StructuralCommandBuffer();
        var catalog = world.Components.All;

        foreach (var column in catalog)
        {
            buffer.RemoveComponent(new RemoveComponentCommand(handle, column.Id));
        }

        buffer.Apply(world);

        var rejections = buffer.Rejections;
        Assert.Equal(catalog.Count, rejections.Length);

        for (var i = 0; i < rejections.Length; i++)
        {
            Assert.NotEqual(StructuralCommandRejectionReason.UnsupportedComponent, rejections[i].Reason);
        }
    }

    /// <summary>A structural position add reaches the world query without indexing the entity.</summary>
    [Fact]
    public void A_position_add_is_visible_to_the_world_query()
    {
        var world = BufferTestKit.NewWorld();
        var handle = world.Create(BufferTestKit.Key(1));
        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<Position>(handle, PositionAt(3, 4)));
        buffer.Apply(world);

        var found = EntityHandle.None;
        foreach (var candidate in world.Query<Position>())
        {
            found = candidate;
        }

        Assert.Equal(handle, found);
    }

    /// <summary>
    /// A spawn and a position add applied through the buffer do not index the entity; the host must
    /// reconcile the spatial index after the boundary or <see cref="ZoneSpatialIndex.Validate"/> fails.
    /// </summary>
    [Fact]
    public void A_spawn_and_position_add_need_spatial_reconciliation()
    {
        var world = BufferTestKit.NewWorld();
        var index = new ZoneSpatialIndex();
        var position = PositionAt(3, 4);
        var buffer = new StructuralCommandBuffer();

        buffer.Spawn(new SpawnEntityCommand(BufferTestKit.Key(1)));
        buffer.Apply(world);

        var handle = FindByKey(world, BufferTestKit.Key(1));
        Assert.NotEqual(EntityHandle.None, handle);

        buffer.AddComponent(new AddComponentCommand<Position>(handle, position));
        buffer.Apply(world);

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));

        index.Add(handle, world.Read<Position>(handle), collidable: false);
        index.Validate(world);
        Assert.Contains(handle, index.QueryChunk(ChunkCoord.FromTile(position.Tile)).ToArray());

        var destroy = new StructuralCommandBuffer();
        destroy.Destroy(new DestroyEntityCommand(handle));
        destroy.Apply(world);

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));

        index.Remove(handle);
        index.Validate(world);
    }

    /// <summary>Builds a non-default position on a fixed map and tile.</summary>
    private static Position PositionAt(int x, int y)
    {
        var tile = new TilePosition(x, y);
        return new Position(new MapId(BufferTestKit.Revision.Value), WorldPosition.FromTile(tile), Direction.Down);
    }

    /// <summary>Applying a warmed batch allocates nothing beyond the mutations the world already sized for.</summary>
    [Fact]
    public void A_warm_apply_allocates_nothing()
    {
        var world = BufferTestKit.NewWorld();
        var buffer = new StructuralCommandBuffer();
        var handles = new EntityHandle[1_000];

        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.Create(BufferTestKit.Key(i + 1));
        }

        _ = MeasureAdds(world, buffer, handles);
        _ = MeasureRemovals(world, buffer, handles);
        _ = MeasureAdds(world, buffer, handles);
        _ = MeasureRemovals(world, buffer, handles);

        var allocated = MeasureAdds(world, buffer, handles);

        Assert.Equal(0, allocated);
    }

    /// <summary>Finds the live handle of a key without relying on enumeration order.</summary>
    private static EntityHandle FindByKey(World world, EntityKey key)
    {
        foreach (var handle in world.Entities.Alive())
        {
            if (world.Entities.Key(handle) == key)
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    /// <summary>Runs one add/apply batch and reports the bytes it allocated on this thread.</summary>
    private static long MeasureAdds(World world, StructuralCommandBuffer buffer, EntityHandle[] handles)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < handles.Length; i++)
        {
            buffer.AddComponent(new AddComponentCommand<VitalPools>(handles[i], new VitalPools(1, 2, 3, 4)));
        }

        buffer.Apply(world);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Runs one remove/apply batch and reports the bytes it allocated on this thread.</summary>
    private static long MeasureRemovals(World world, StructuralCommandBuffer buffer, EntityHandle[] handles)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < handles.Length; i++)
        {
            buffer.RemoveComponent(
                new RemoveComponentCommand(
                    handles[i],
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>()
                )
            );
        }

        buffer.Apply(world);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
