using System.Reflection;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies generational slot identity, reuse, retirement, signatures, and iteration order.</summary>
public sealed class EntityTableTests
{
    private static World NewWorld()
    {
        var world = new World();
        world.Components.Register<TestPosition>(1);
        world.Components.Register<TestVelocity>(2);
        world.Components.Register<TestHealth>(3);
        return world;
    }

    /// <summary>Slot zero is a valid slot and the first generation is one.</summary>
    [Fact]
    public void First_entity_uses_slot_zero_and_generation_one()
    {
        var world = NewWorld();
        var table = world.Entities;

        var handle = world.CreateExternal();

        Assert.Equal(0u, handle.Index);
        Assert.Equal(1u, handle.Generation);
        Assert.Equal(1, table.AliveCount);
        Assert.Equal(1, table.Capacity);
        Assert.True(table.IsAlive(handle));
        Assert.Equal(EntityFlags.Alive, table.Flags(handle));
    }

    /// <summary>Destroying invalidates the handle, and reuse increments the generation.</summary>
    [Fact]
    public void Reuse_increments_the_generation_and_rejects_the_stale_handle()
    {
        var world = NewWorld();
        var table = world.Entities;
        var first = world.CreateExternal();
        var firstKey = table.Key(first);

        Assert.True(world.Destroy(first));
        Assert.False(table.IsAlive(first));
        Assert.Equal(0, table.AliveCount);

        var second = world.CreateExternal();

        Assert.Equal(first.Index, second.Index);
        Assert.Equal(first.Generation + 1, second.Generation);
        Assert.True(table.IsAlive(second));
        Assert.False(table.IsAlive(first));
        Assert.NotEqual(firstKey, table.Key(second));
        Assert.Equal(1, table.Capacity);
    }

    /// <summary>A stale handle cannot read a key or signature.</summary>
    [Fact]
    public void Stale_handles_throw_when_resolved()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handle = world.CreateExternal();
        _ = world.Destroy(handle);

        Assert.Throws<InvalidOperationException>(() => table.Key(handle));
        Assert.Throws<InvalidOperationException>(() => table.Signature(handle));
        Assert.Throws<InvalidOperationException>(() => table.Flags(handle));
        Assert.False(world.Add(handle, new TestPosition(1, 1)));
        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = world.Read<TestPosition>(handle);
        });
    }

    /// <summary>Destroying twice, or destroying None, changes nothing.</summary>
    [Fact]
    public void Destroying_an_invalid_handle_returns_false()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handle = world.CreateExternal();

        Assert.True(world.Destroy(handle));
        Assert.False(world.Destroy(handle));
        Assert.False(world.Destroy(EntityHandle.None));
        Assert.False(table.IsAlive(new EntityHandle(0, 1)));
        Assert.Equal(0, table.AliveCount);
    }

    /// <summary>An empty key is not a valid entity identity.</summary>
    [Fact]
    public void Create_rejects_an_empty_key()
    {
        var world = NewWorld();

        Assert.Throws<ArgumentException>(() => world.Create(EntityKey.Empty));
        Assert.Equal(0, world.Entities.AliveCount);
    }

    /// <summary>A slot whose generation would overflow is retired instead of wrapping.</summary>
    [Fact]
    public void Generation_overflow_retires_the_slot()
    {
        var world = NewWorld();
        var table = world.Entities;
        var first = world.CreateExternal();
        Assert.True(world.Destroy(first));

        // Force the free slot to the last generation value. Reaching it through create/destroy would
        // need 2^32 iterations, so the test seeds the slot state directly.
        var generations = (uint[])
            typeof(EntityTable)
                .GetField("_generations", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(table)!;
        generations[0] = uint.MaxValue;

        var last = world.CreateExternal();
        Assert.Equal(0u, last.Index);
        Assert.Equal(uint.MaxValue, last.Generation);
        Assert.True(world.Destroy(last));

        var afterOverflow = world.CreateExternal();
        var next = world.CreateExternal();

        Assert.NotEqual(last.Index, afterOverflow.Index);
        Assert.Equal(1u, afterOverflow.Index);
        Assert.Equal(2u, next.Index);
        Assert.False(table.IsAlive(last));
    }

    /// <summary>Signature bits can be added and removed, and copies never alias the table.</summary>
    [Fact]
    public void Signature_tracks_component_bits_without_exposing_mutable_state()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handle = world.CreateExternal();

        Assert.True(world.Add(handle, new TestPosition(1, 1)));
        Assert.True(world.Add(handle, new TestVelocity(2, 2)));

        var signature = table.Signature(handle);
        Assert.Equal(2, signature.Count);
        Assert.True(signature.Has(1));
        Assert.True(signature.Has(2));
        Assert.False(signature.Has(7));

        signature.ClearAll();
        Assert.Equal(2, table.Signature(handle).Count);

        Assert.True(world.Remove<TestPosition>(handle));
        Assert.False(table.Signature(handle).Has(1));
        Assert.True(table.Signature(handle).Has(2));
    }

    /// <summary>The reserved component identity zero and ids beyond the bitset are rejected.</summary>
    [Fact]
    public void Signature_rejects_reserved_and_out_of_range_component_ids()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handle = world.CreateExternal();

        Assert.IsType<ArgumentOutOfRangeException>(InvokeSignatureMutation(table, "AddToSignature", handle, 0));
        Assert.IsType<ArgumentOutOfRangeException>(InvokeSignatureMutation(table, "AddToSignature", handle, 256));
        Assert.IsType<ArgumentOutOfRangeException>(InvokeSignatureMutation(table, "RemoveFromSignature", handle, 0));
    }

    /// <summary>TryGetHandle resolves a live slot and rejects out-of-range, free, and retired slots.</summary>
    [Fact]
    public void TryGetHandle_resolves_only_live_slots()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handle = world.CreateExternal();

        Assert.True(table.TryGetHandle((int)handle.Index, out var live));
        Assert.Equal(handle, live);

        Assert.False(table.TryGetHandle(-1, out var negative));
        Assert.True(negative.IsNone);

        Assert.False(table.TryGetHandle((int)handle.Index + 10, out var outOfRange));
        Assert.True(outOfRange.IsNone);

        Assert.True(world.Destroy(handle));
        Assert.False(table.TryGetHandle((int)handle.Index, out var dead));
        Assert.True(dead.IsNone);

        var reused = world.CreateExternal();
        Assert.True(table.TryGetHandle((int)reused.Index, out var current));
        Assert.Equal(reused, current);
        Assert.NotEqual(handle, current);
    }

    /// <summary>Alive enumeration is ascending and stable across removals.</summary>
    [Fact]
    public void Alive_enumeration_is_ascending_and_skips_dead_slots()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handles = new EntityHandle[5];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.CreateExternal();
        }

        Assert.True(world.Destroy(handles[1]));
        Assert.True(world.Destroy(handles[3]));

        var visited = new List<uint>();
        foreach (var handle in table.Alive())
        {
            visited.Add(handle.Index);
            Assert.True(table.IsAlive(handle));
        }

        Assert.Equal([0u, 2u, 4u], visited);
    }

    /// <summary>Capacity only grows and counts every allocated slot.</summary>
    [Fact]
    public void Capacity_grows_and_free_slots_are_reused()
    {
        var world = NewWorld();
        var table = world.Entities;
        var handles = new EntityHandle[8];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.CreateExternal();
        }

        Assert.Equal(8, table.Capacity);
        Assert.Equal(8, table.AliveCount);

        _ = world.Destroy(handles[2]);
        _ = world.Destroy(handles[5]);

        Assert.Equal(8, table.Capacity);
        Assert.Equal(6, table.AliveCount);

        var reused = world.CreateExternal();
        Assert.Equal(8, table.Capacity);
        Assert.True(reused.Index is 5u or 2u);
    }

    /// <summary>
    /// Invokes an assembly-internal signature mutator, proving its argument validation from outside
    /// the simulation assembly now that the operation is not part of the public surface.
    /// </summary>
    private static Exception InvokeSignatureMutation(
        EntityTable table,
        string methodName,
        EntityHandle handle,
        ushort componentId
    )
    {
        var method = typeof(EntityTable).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var exception = Assert.Throws<TargetInvocationException>(() => method.Invoke(table, [handle, componentId]));
        return exception.InnerException!;
    }
}
