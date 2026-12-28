using System.Reflection;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Tests.Scheduling;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies world lifecycle, component mutation, signatures, revisions, and change records.</summary>
public sealed class WorldTests
{
    private static World NewWorld()
    {
        var world = new World();
        world.Components.Register<TestPosition>(1);
        world.Components.Register<TestVelocity>(2);
        world.Components.Register<TestHealth>(3);
        return world;
    }

    /// <summary>Create records a spawn with the explicit key and leaves the signature empty.</summary>
    [Fact]
    public void Create_records_a_spawn_with_the_supplied_key()
    {
        var world = NewWorld();
        var key = EntityKey.New();

        var handle = world.Create(key);

        Assert.True(world.Entities.IsAlive(handle));
        Assert.Equal(key, world.Entities.Key(handle));
        Assert.True(world.Entities.Signature(handle).IsEmpty);
        Assert.Equal(0UL, world.Revision);

        var changes = world.Changes.StructuralChanges;
        Assert.Equal(1, changes.Length);
        Assert.Equal(StructuralChangeKind.Spawned, changes[0].Kind);
        Assert.Equal(handle, changes[0].Entity);
        Assert.Equal(key, changes[0].Key);
        Assert.Equal(0, changes[0].ComponentId);
    }

    /// <summary>CreateExternal generates a non-empty identity for ingress-created entities.</summary>
    [Fact]
    public void CreateExternal_generates_a_key()
    {
        var world = NewWorld();

        var handle = world.CreateExternal();

        Assert.False(world.Entities.Key(handle).IsEmpty);
    }

    /// <summary>An explicit empty key is rejected.</summary>
    [Fact]
    public void Create_rejects_an_empty_key()
    {
        var world = NewWorld();

        Assert.Throws<ArgumentException>(() => world.Create(EntityKey.Empty));
        Assert.Equal(0, world.Entities.AliveCount);
    }

    /// <summary>Add stores the component, updates the signature, and records the addition.</summary>
    [Fact]
    public void Add_updates_the_signature_and_records_the_change()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();

        Assert.True(world.Add(handle, new TestPosition(4, 5)));

        Assert.True(world.Has<TestPosition>(handle));
        Assert.Equal(new TestPosition(4, 5), world.Read<TestPosition>(handle));
        Assert.True(world.Entities.Signature(handle).Has(1));
        Assert.False(world.Entities.Signature(handle).Has(2));

        var change = world.Changes.StructuralChanges[1];
        Assert.Equal(StructuralChangeKind.ComponentAdded, change.Kind);
        Assert.Equal(handle, change.Entity);
        Assert.Equal(world.Entities.Key(handle), change.Key);
        Assert.Equal(1, change.ComponentId);
    }

    /// <summary>Adding a component twice, or to a dead entity, fails without changing state.</summary>
    [Fact]
    public void Add_rejects_duplicates_and_dead_entities()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        Assert.True(world.Add(handle, new TestPosition(1, 1)));

        Assert.False(world.Add(handle, new TestPosition(2, 2)));
        Assert.Equal(new TestPosition(1, 1), world.Read<TestPosition>(handle));

        _ = world.Destroy(handle);
        Assert.False(world.Add(handle, new TestPosition(3, 3)));
    }

    /// <summary>Adding an unregistered component is a programmer error.</summary>
    [Fact]
    public void Add_requires_a_registered_component()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();

        Assert.Throws<KeyNotFoundException>(() =>
        {
            _ = world.Add(handle, new UnregisteredComponent(1));
        });
        Assert.Throws<KeyNotFoundException>(() =>
        {
            _ = world.Has<UnregisteredComponent>(handle);
        });
    }

    /// <summary>Remove clears the signature bit, drops the value, and records the removal.</summary>
    [Fact]
    public void Remove_clears_the_signature_and_records_the_change()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(8, 9));

        Assert.True(world.Remove<TestPosition>(handle));

        Assert.False(world.Has<TestPosition>(handle));
        Assert.False(world.Entities.Signature(handle).Has(1));
        Assert.Equal(0, world.Components.Get<TestPosition>().Count);

        var change = world.Changes.StructuralChanges[2];
        Assert.Equal(StructuralChangeKind.ComponentRemoved, change.Kind);
        Assert.Equal(handle, change.Entity);
        Assert.Equal(1, change.ComponentId);
    }

    /// <summary>Removing an absent component or removing from a dead entity fails.</summary>
    [Fact]
    public void Remove_returns_false_when_absent()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();

        Assert.False(world.Remove<TestPosition>(handle));

        _ = world.Destroy(handle);
        Assert.False(world.Remove<TestPosition>(handle));
    }

    /// <summary>Destroy removes every registered component and records a despawn with the key.</summary>
    [Fact]
    public void Destroy_removes_all_components_and_records_a_despawn()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        var key = world.Entities.Key(handle);
        _ = world.Add(handle, new TestPosition(1, 2));
        _ = world.Add(handle, new TestVelocity(3, 4));
        _ = world.Add(handle, new TestHealth(5));

        Assert.True(world.Destroy(handle));

        Assert.False(world.Entities.IsAlive(handle));
        Assert.False(world.Has<TestPosition>(handle));
        Assert.Equal(0, world.Components.Get<TestPosition>().Count);
        Assert.Equal(0, world.Components.Get<TestVelocity>().Count);
        Assert.Equal(0, world.Components.Get<TestHealth>().Count);
        Assert.Equal(0, world.Entities.AliveCount);

        var changes = world.Changes.StructuralChanges;
        var despawn = changes[^1];
        Assert.Equal(StructuralChangeKind.Despawned, despawn.Kind);
        Assert.Equal(handle, despawn.Entity);
        Assert.Equal(key, despawn.Key);
        Assert.Equal(0, despawn.ComponentId);
        Assert.False(world.Destroy(handle));
    }

    /// <summary>A write bumps the global and component revisions and marks the exact component.</summary>
    [Fact]
    public void Write_bumps_revisions_and_marks_the_component()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(1, 1));

        using (var scope = world.Write<TestPosition>(handle))
        {
            scope.Value = new TestPosition(10, 20);
        }

        Assert.Equal(1UL, world.Revision);
        Assert.Equal(1UL, world.Components.Get<TestPosition>().Revision(handle));
        Assert.Equal(new TestPosition(10, 20), world.Read<TestPosition>(handle));
        Assert.Equal(1, world.Changes.DirtyCount);
        Assert.Equal(handle.Index, (uint)world.Changes.DirtyIndices[0]);
        Assert.True(world.Changes.ComponentMask((int)handle.Index).Has(1));
        Assert.False(world.Changes.ComponentMask((int)handle.Index).Has(2));

        using (var scope = world.Write<TestPosition>(handle))
        {
            scope.Value = new TestPosition(11, 21);
        }

        Assert.Equal(2UL, world.Revision);
        Assert.Equal(2UL, world.Components.Get<TestPosition>().Revision(handle));
        Assert.Equal(1, world.Changes.DirtyCount);
    }

    /// <summary>Two component writes mark both bits on the same dirty entity.</summary>
    [Fact]
    public void Writes_to_different_components_accumulate_a_mask()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(0, 0));
        _ = world.Add(handle, new TestVelocity(0, 0));

        using (var scope = world.Write<TestPosition>(handle))
        {
            scope.Value = new TestPosition(2, 2);
        }

        using (var scope = world.Write<TestVelocity>(handle))
        {
            scope.Value = new TestVelocity(1, 1);
        }

        var mask = world.Changes.ComponentMask((int)handle.Index);
        Assert.True(mask.Has(1));
        Assert.True(mask.Has(2));
        Assert.False(mask.Has(3));
        Assert.Equal(1, world.Changes.DirtyCount);
        Assert.Equal(2UL, world.Revision);
    }

    /// <summary>Reads and queries never bump the revision or mark changes.</summary>
    [Fact]
    public void Reads_do_not_record_changes()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(1, 2));
        world.Changes.Clear();

        _ = world.Read<TestPosition>(handle);
        _ = world.Has<TestPosition>(handle);

        var queried = 0;
        foreach (var _ in world.Query<TestPosition>())
        {
            queried++;
        }

        Assert.Equal(1, queried);
        Assert.Equal(0UL, world.Revision);
        Assert.Equal(0, world.Changes.DirtyCount);
        Assert.Empty(world.Changes.StructuralChanges.ToArray());
    }

    /// <summary>Write and Read reject missing components and dead entities.</summary>
    [Fact]
    public void Write_and_read_require_a_live_entity_with_the_component()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();

        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = world.Read<TestPosition>(handle);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var scope = world.Write<TestPosition>(handle);
        });

        _ = world.Destroy(handle);

        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = world.Read<TestPosition>(handle);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var scope = world.Write<TestPosition>(handle);
        });
    }

    /// <summary>Has throws for an unregistered component type, like Add, Read, Write, and Query.</summary>
    [Fact]
    public void Has_throws_for_unregistered_components_and_is_false_for_dead_entities()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(1, 1));

        Assert.True(world.Has<TestPosition>(handle));
        Assert.False(world.Has<TestVelocity>(handle));
        Assert.Throws<KeyNotFoundException>(() =>
        {
            _ = world.Has<UnregisteredComponent>(handle);
        });

        _ = world.Destroy(handle);
        Assert.False(world.Has<TestPosition>(handle));
        Assert.Throws<KeyNotFoundException>(() =>
        {
            _ = world.Has<UnregisteredComponent>(handle);
        });
    }

    /// <summary>A destroyed then reused slot does not resurrect the stale handle's components.</summary>
    [Fact]
    public void Reused_slots_do_not_inherit_stale_component_state()
    {
        var world = NewWorld();
        var first = world.CreateExternal();
        _ = world.Add(first, new TestPosition(4, 4));
        _ = world.Destroy(first);

        var second = world.CreateExternal();

        Assert.Equal(first.Index, second.Index);
        Assert.NotEqual(first.Generation, second.Generation);
        Assert.False(world.Has<TestPosition>(second));
        Assert.False(world.Entities.IsAlive(first));
    }

    /// <summary>A reused slot starts with an empty component signature.</summary>
    [Fact]
    public void Reused_slot_starts_with_an_empty_signature()
    {
        var world = NewWorld();
        var first = world.Create(EntityKey.New());
        _ = world.Add(first, new TestPosition(1, 1));
        _ = world.Add(first, new TestVelocity(2, 2));
        _ = world.Destroy(first);

        var reused = world.CreateExternal();

        Assert.Equal(first.Index, reused.Index);
        Assert.True(world.Entities.Signature(reused).IsEmpty);
    }

    /// <summary>Destroy forgets the dirty mask of the index even when the slot is not reused.</summary>
    [Fact]
    public void Destroy_forgets_the_dirty_record_of_the_destroyed_slot()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(1, 1));

        using (var scope = world.Write<TestPosition>(handle))
        {
            scope.Value = new TestPosition(2, 2);
        }

        Assert.Equal(1, world.Changes.DirtyCount);
        Assert.True(world.Changes.ComponentMask((int)handle.Index).Has(1));

        Assert.True(world.Destroy(handle));

        Assert.Equal(0, world.Changes.DirtyCount);
        Assert.True(world.Changes.ComponentMask((int)handle.Index).IsEmpty);
        Assert.Empty(world.Changes.DirtyIndices.ToArray());
    }

    /// <summary>
    /// A write recorded before destruction must not leak into the entity that reuses the slot: the
    /// reused index carries exactly the components written for the new entity.
    /// </summary>
    [Fact]
    public void Destroyed_slot_mask_does_not_leak_into_a_reused_entity()
    {
        var world = NewWorld();
        var destroyed = world.Create(EntityKey.New());
        _ = world.Add(destroyed, new TestPosition(1, 1));

        using (var scope = world.Write<TestPosition>(destroyed))
        {
            scope.Value = new TestPosition(2, 2);
        }

        Assert.True(world.Destroy(destroyed));

        var reused = world.CreateExternal();
        Assert.Equal(destroyed.Index, reused.Index);
        Assert.NotEqual(destroyed.Generation, reused.Generation);

        _ = world.Add(reused, new TestVelocity(3, 4));
        using (var scope = world.Write<TestVelocity>(reused))
        {
            scope.Value = new TestVelocity(5, 6);
        }

        var index = (int)reused.Index;
        var mask = world.Changes.ComponentMask(index);

        Assert.Equal(1, mask.Count);
        Assert.True(mask.Has(2));
        Assert.False(mask.Has(1));
        Assert.Equal([index], world.Changes.DirtyIndices.ToArray());
        Assert.Equal(new TestVelocity(5, 6), world.Read<TestVelocity>(reused));
    }

    /// <summary>A stale handle cannot add, remove, write, read, or report components on a reused slot.</summary>
    [Fact]
    public void Stale_handles_cannot_mutate_a_reused_slot()
    {
        var world = NewWorld();
        var stale = world.CreateExternal();
        _ = world.Add(stale, new TestPosition(9, 9));
        _ = world.Destroy(stale);

        var reused = world.CreateExternal();
        _ = world.Add(reused, new TestVelocity(1, 2));
        Assert.Equal(stale.Index, reused.Index);

        Assert.False(world.Add(stale, new TestPosition(3, 3)));
        Assert.False(world.Remove<TestPosition>(stale));
        Assert.False(world.Has<TestPosition>(stale));
        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = world.Read<TestPosition>(stale);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var scope = world.Write<TestPosition>(stale);
        });

        Assert.True(world.Has<TestVelocity>(reused));
        Assert.False(world.Has<TestPosition>(reused));
        Assert.Equal(new TestVelocity(1, 2), world.Read<TestVelocity>(reused));
    }

    /// <summary>A structural add on the same column invalidates an open write scope.</summary>
    [Fact]
    public void A_structural_add_inside_a_write_scope_is_rejected()
    {
        var world = NewWorld();
        var scoped = world.CreateExternal();
        var other = world.CreateExternal();
        _ = world.Add(scoped, new TestPosition(1, 1));

        var scope = world.Write<TestPosition>(scoped);
        scope.Value = new TestPosition(2, 2);
        Assert.True(world.Add(other, new TestPosition(3, 3)));

        AssertScopeRejected(scope);

        Assert.Equal(0UL, world.Revision);
        Assert.Equal(0, world.Changes.DirtyCount);
        Assert.Equal(0UL, world.Components.Get<TestPosition>().Revision(scoped));
    }

    /// <summary>Destroying the scoped entity invalidates an open write scope.</summary>
    [Fact]
    public void Destroy_inside_a_write_scope_is_rejected()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(1, 1));

        var scope = world.Write<TestPosition>(handle);
        Assert.True(world.Destroy(handle));

        AssertScopeRejected(scope);

        Assert.Equal(0UL, world.Revision);
        Assert.Equal(0, world.Changes.DirtyCount);
        Assert.Equal(0UL, world.Components.Get<TestPosition>().Revision(handle));
    }

    /// <summary>Disposing a write scope twice commits exactly one revision and one dirty mark.</summary>
    [Fact]
    public void Write_scope_dispose_is_idempotent()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(0, 0));

        var scope = world.Write<TestPosition>(handle);
        scope.Value = new TestPosition(1, 1);
        scope.Dispose();
        scope.Dispose();

        Assert.Equal(1UL, world.Revision);
        Assert.Equal(1UL, world.Components.Get<TestPosition>().Revision(handle));
        Assert.Equal(1, world.Changes.DirtyCount);
    }

    /// <summary>The world starts at the requested tick and exposes it unchanged.</summary>
    [Fact]
    public void World_exposes_its_tick()
    {
        var world = new World(new Core.Time.Tick(42));

        Assert.Equal(42, world.Tick.Value);
    }

    /// <summary>Tick advancement accepts a later tick and rejects moving backwards.</summary>
    [Fact]
    public void AdvanceTick_moves_forward_and_rejects_going_backwards()
    {
        var world = new World(new Core.Time.Tick(7));
        var advance = typeof(World).GetMethod("AdvanceTick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(advance);

        _ = advance.Invoke(world, [new Core.Time.Tick(8)]);
        Assert.Equal(8, world.Tick.Value);

        var backwards = Assert.Throws<TargetInvocationException>(() => advance.Invoke(world, [new Core.Time.Tick(7)]));
        Assert.IsType<ArgumentOutOfRangeException>(backwards.InnerException);
        Assert.Equal(8, world.Tick.Value);
    }

    /// <summary>CopyTo copies the key and every component into a matching world.</summary>
    [Fact]
    public void CopyTo_copies_the_key_and_every_component()
    {
        var source = NewWorld();
        var target = NewWorld();
        var key = EntityKey.New();
        var handle = source.Create(key);
        Assert.True(source.Add(handle, new TestPosition(4, 5)));
        Assert.True(source.Add(handle, new TestHealth(9)));

        var copy = source.CopyTo(handle, target);

        Assert.True(target.Entities.IsAlive(copy));
        Assert.Equal(key, target.Entities.Key(copy));
        Assert.Equal(new TestPosition(4, 5), target.Read<TestPosition>(copy));
        Assert.Equal(new TestHealth(9), target.Read<TestHealth>(copy));
        Assert.False(target.Has<TestVelocity>(copy));
        Assert.True(source.Entities.IsAlive(handle));
    }

    /// <summary>A duplicate key is refused before the target is mutated.</summary>
    [Fact]
    public void CopyTo_rejects_a_duplicate_key_without_mutating_the_target()
    {
        var source = NewWorld();
        var target = NewWorld();
        var key = EntityKey.New();
        var handle = source.Create(key);
        Assert.True(source.Add(handle, new TestPosition(4, 5)));
        var existing = target.Create(key);
        var changesBefore = target.Changes.StructuralChanges.Length;

        var error = Assert.Throws<InvalidOperationException>(() => source.CopyTo(handle, target));

        Assert.Contains("already holds an entity", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, target.Entities.AliveCount);
        Assert.True(target.Entities.IsAlive(existing));
        Assert.Equal(changesBefore, target.Changes.StructuralChanges.Length);
    }

    /// <summary>A component registry mismatch is refused before the target is mutated.</summary>
    [Fact]
    public void CopyTo_rejects_a_component_registry_mismatch_without_mutating_the_target()
    {
        var source = NewWorld();
        var target = new World();
        target.Components.Register<TestPosition>(1);
        target.Components.Register<TestVelocity>(2);
        var handle = source.Create(EntityKey.New());
        Assert.True(source.Add(handle, new TestPosition(4, 5)));

        var error = Assert.Throws<InvalidOperationException>(() => source.CopyTo(handle, target));

        Assert.Contains("component set", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, target.Entities.AliveCount);
        Assert.Equal(0, target.Changes.StructuralChanges.Length);
    }

    /// <summary>A mid-copy failure removes the copy and its change-journal entries, preserving earlier changes.</summary>
    [Fact]
    public void CopyTo_mid_copy_failure_rolls_back_the_target_and_its_change_journal()
    {
        var source = NewWorld();
        var target = NewWorld();
        var existing = target.Create(EntityKey.New());
        var changesBefore = target.Changes.StructuralChanges.Length;

        var handle = source.Create(EntityKey.New());
        Assert.True(source.Add(handle, new TestPosition(4, 5)));
        Assert.True(source.Add(handle, new TestVelocity(1, 2)));

        // The target system declares only TestPosition: copying TestVelocity fails its write guard mid-copy.
        var graph = SystemGraph.Build(
            target.Components,
            [
                SystemDescriptor.FromInstance(
                    new CopyToSystem(source, handle),
                    name: null,
                    stage: null,
                    enforceWrites: true
                ),
            ]
        );
        var context = SchedulingTestKit.NewContext(target, tick: 1);

        InvalidOperationException? error = null;
        try
        {
            graph.Execute(in context);
        }
        catch (InvalidOperationException exception)
        {
            error = exception;
        }

        Assert.NotNull(error);
        Assert.Contains(nameof(TestVelocity), error.Message, StringComparison.Ordinal);
        Assert.Equal(1, target.Entities.AliveCount);
        Assert.True(target.Entities.IsAlive(existing));
        Assert.Equal(0, target.Components.Get<TestPosition>().Count);
        Assert.Equal(0, target.Components.Get<TestVelocity>().Count);
        Assert.Equal(changesBefore, target.Changes.StructuralChanges.Length);
        Assert.Equal(0UL, target.Revision);
    }

    /// <summary>RollbackSpawn removes the entity and restores the change set and revision.</summary>
    [Fact]
    public void RollbackSpawn_removes_the_entity_and_restores_the_change_set_and_revision()
    {
        var world = NewWorld();
        var existing = world.Create(EntityKey.New());
        _ = world.Add(existing, new TestPosition(1, 2));
        var structuralStart = world.Changes.StructuralChanges.Length;
        var revisionStart = world.Revision;

        var handle = world.Create(EntityKey.New());
        _ = world.Add(handle, new TestHealth(9));
        using (var write = world.Write<TestHealth>(handle))
        {
            write.Value = new TestHealth(10);
        }

        Assert.Equal(1UL, world.Revision);
        Assert.Equal(1, world.Changes.DirtyCount);

        world.RollbackSpawn(handle, structuralStart, revisionStart);

        Assert.False(world.Entities.IsAlive(handle));
        Assert.True(world.Entities.IsAlive(existing));
        Assert.Equal(1, world.Entities.AliveCount);
        Assert.Equal(0, world.Components.Get<TestHealth>().Count);
        Assert.Equal(new TestPosition(1, 2), world.Read<TestPosition>(existing));
        Assert.Equal(structuralStart, world.Changes.StructuralChanges.Length);
        Assert.Equal(revisionStart, world.Revision);
        Assert.Equal(0, world.Changes.DirtyCount);
        Assert.True(world.Changes.ComponentMask((int)handle.Index).IsEmpty);
    }

    /// <summary>A representative component satisfies the unmanaged constraint of the world API.</summary>
    [Fact]
    public void Component_types_satisfy_the_unmanaged_constraint()
    {
        AcceptsUnmanaged<TestPosition>();
        AcceptsUnmanaged<TestVelocity>();
        AcceptsUnmanaged<TestHealth>();
    }

    private static void AcceptsUnmanaged<T>()
        where T : unmanaged { }

    private static void AssertScopeRejected(WriteScope<TestPosition> scope)
    {
        var threw = false;
        try
        {
            scope.Dispose();
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        Assert.True(threw, "The stale write scope was committed instead of rejected.");
    }

    /// <summary>Calls CopyTo inside a system whose declared writes do not cover every copied component.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(TestPosition)])]
    private sealed class CopyToSystem(World source, EntityHandle handle) : ISystem
    {
        public void Execute(in SystemContext context) => _ = source.CopyTo(handle, context.World);
    }

    private readonly record struct UnregisteredComponent(int Value);
}
