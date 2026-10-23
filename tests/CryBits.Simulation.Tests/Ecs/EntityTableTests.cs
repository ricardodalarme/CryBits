using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using System.Reflection;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies generational slot identity, reuse, retirement, signatures, and iteration order.</summary>
public sealed class EntityTableTests
{
    /// <summary>Slot zero is a valid slot and the first generation is one.</summary>
    [Fact]
    public void First_entity_uses_slot_zero_and_generation_one()
    {
        var table = new EntityTable();

        var handle = table.Create(EntityKey.New());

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
        var table = new EntityTable();
        var first = table.Create(EntityKey.New());
        var firstKey = table.Key(first);

        Assert.True(table.Destroy(first));
        Assert.False(table.IsAlive(first));
        Assert.Equal(0, table.AliveCount);

        var second = table.Create(EntityKey.New());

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
        var table = new EntityTable();
        var handle = table.Create(EntityKey.New());
        _ = table.Destroy(handle);

        Assert.Throws<InvalidOperationException>(() => table.Key(handle));
        Assert.Throws<InvalidOperationException>(() => table.Signature(handle));
        Assert.Throws<InvalidOperationException>(() => table.AddToSignature(handle, 1));
    }

    /// <summary>Destroying twice, or destroying None, changes nothing.</summary>
    [Fact]
    public void Destroying_an_invalid_handle_returns_false()
    {
        var table = new EntityTable();
        var handle = table.Create(EntityKey.New());

        Assert.True(table.Destroy(handle));
        Assert.False(table.Destroy(handle));
        Assert.False(table.Destroy(EntityHandle.None));
        Assert.False(table.IsAlive(new EntityHandle(0, 1)));
        Assert.Equal(0, table.AliveCount);
    }

    /// <summary>An empty key is not a valid entity identity.</summary>
    [Fact]
    public void Create_rejects_an_empty_key()
    {
        var table = new EntityTable();

        Assert.Throws<ArgumentException>(() => table.Create(EntityKey.Empty));
        Assert.Equal(0, table.AliveCount);
    }

    /// <summary>A slot whose generation would overflow is retired instead of wrapping.</summary>
    [Fact]
    public void Generation_overflow_retires_the_slot()
    {
        var table = new EntityTable();
        var first = table.Create(EntityKey.New());
        Assert.True(table.Destroy(first));

        // Force the free slot to the last generation value. Reaching it through create/destroy would
        // need 2^32 iterations, so the test seeds the slot state directly.
        var generations = (uint[])typeof(EntityTable)
            .GetField("_generations", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(table)!;
        generations[0] = uint.MaxValue;

        var last = table.Create(EntityKey.New());
        Assert.Equal(0u, last.Index);
        Assert.Equal(uint.MaxValue, last.Generation);
        Assert.True(table.Destroy(last));

        var afterOverflow = table.Create(EntityKey.New());
        var next = table.Create(EntityKey.New());

        Assert.NotEqual(last.Index, afterOverflow.Index);
        Assert.Equal(1u, afterOverflow.Index);
        Assert.Equal(2u, next.Index);
        Assert.False(table.IsAlive(last));
    }

    /// <summary>Signature bits can be added and removed, and copies never alias the table.</summary>
    [Fact]
    public void Signature_tracks_component_bits_without_exposing_mutable_state()
    {
        var table = new EntityTable();
        var handle = table.Create(EntityKey.New());

        table.AddToSignature(handle, 1);
        table.AddToSignature(handle, 7);

        var signature = table.Signature(handle);
        Assert.Equal(2, signature.Count);
        Assert.True(signature.Has(1));
        Assert.True(signature.Has(7));
        Assert.False(signature.Has(2));

        signature.ClearAll();
        Assert.Equal(2, table.Signature(handle).Count);

        table.RemoveFromSignature(handle, 1);
        Assert.False(table.Signature(handle).Has(1));
        Assert.True(table.Signature(handle).Has(7));
    }

    /// <summary>The reserved component identity zero is rejected.</summary>
    [Fact]
    public void Signature_rejects_the_reserved_component_id()
    {
        var table = new EntityTable();
        var handle = table.Create(EntityKey.New());

        Assert.Throws<ArgumentOutOfRangeException>(() => table.AddToSignature(handle, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.AddToSignature(handle, 256));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.RemoveFromSignature(handle, 0));
    }

    /// <summary>Alive enumeration is ascending and stable across removals.</summary>
    [Fact]
    public void Alive_enumeration_is_ascending_and_skips_dead_slots()
    {
        var table = new EntityTable();
        var handles = new EntityHandle[5];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = table.Create(EntityKey.New());
        }

        Assert.True(table.Destroy(handles[1]));
        Assert.True(table.Destroy(handles[3]));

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
        var table = new EntityTable();
        var handles = new EntityHandle[8];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = table.Create(EntityKey.New());
        }

        Assert.Equal(8, table.Capacity);
        Assert.Equal(8, table.AliveCount);

        _ = table.Destroy(handles[2]);
        _ = table.Destroy(handles[5]);

        Assert.Equal(8, table.Capacity);
        Assert.Equal(6, table.AliveCount);

        var reused = table.Create(EntityKey.New());
        Assert.Equal(8, table.Capacity);
        Assert.True(reused.Index is 5u or 2u);
    }
}
