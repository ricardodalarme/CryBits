using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies ascending, allocation-free query iteration and component filtering.</summary>
public sealed class QueryTests
{
    private static World NewWorld()
    {
        var world = new World();
        world.Components.Register<TestPosition>(1);
        world.Components.Register<TestVelocity>(2);
        world.Components.Register<TestHealth>(3);
        return world;
    }

    private static List<uint> Indices<T1>(QueryEnumerable<T1> query)
        where T1 : unmanaged
    {
        var indices = new List<uint>();
        foreach (var handle in query)
        {
            indices.Add(handle.Index);
        }

        return indices;
    }

    private static List<uint> Indices<T1, T2>(QueryEnumerable<T1, T2> query)
        where T1 : unmanaged
        where T2 : unmanaged
    {
        var indices = new List<uint>();
        foreach (var handle in query)
        {
            indices.Add(handle.Index);
        }

        return indices;
    }

    private static List<uint> Indices<T1, T2, T3>(QueryEnumerable<T1, T2, T3> query)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        var indices = new List<uint>();
        foreach (var handle in query)
        {
            indices.Add(handle.Index);
        }

        return indices;
    }

    /// <summary>Single and multi-component queries yield ascending slots and skip partial matches.</summary>
    [Fact]
    public void Queries_filter_by_component_and_yield_ascending_slots()
    {
        var world = NewWorld();
        var handles = new EntityHandle[5];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.CreateExternal();
            _ = world.Add(handles[i], new TestPosition(i, i));
        }

        _ = world.Add(handles[0], new TestVelocity(0, 0));
        _ = world.Add(handles[2], new TestVelocity(0, 0));
        _ = world.Add(handles[4], new TestVelocity(0, 0));

        _ = world.Add(handles[2], new TestHealth(10));
        _ = world.Add(handles[4], new TestHealth(10));

        Assert.Equal([0u, 1u, 2u, 3u, 4u], Indices(world.Query<TestPosition>()));
        Assert.Equal([0u, 2u, 4u], Indices(world.Query<TestPosition, TestVelocity>()));
        Assert.Equal([2u, 4u], Indices(world.Query<TestPosition, TestVelocity, TestHealth>()));
    }

    /// <summary>Query order stays ascending after removals and slot reuse.</summary>
    [Fact]
    public void Query_order_is_stable_after_removals_and_reuse()
    {
        var world = NewWorld();
        var handles = new EntityHandle[6];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.CreateExternal();
            _ = world.Add(handles[i], new TestPosition(i, i));
        }

        Assert.True(world.Remove<TestPosition>(handles[2]));
        Assert.True(world.Destroy(handles[4]));

        Assert.Equal([0u, 1u, 3u, 5u], Indices(world.Query<TestPosition>()));

        var reused = world.CreateExternal();
        Assert.Equal(handles[4].Index, reused.Index);
        _ = world.Add(reused, new TestPosition(9, 9));

        Assert.Equal([0u, 1u, 3u, 4u, 5u], Indices(world.Query<TestPosition>()));
    }

    /// <summary>Enumerating an empty query is a no-op and leaves Current at None.</summary>
    [Fact]
    public void Empty_query_leaves_current_at_none()
    {
        var world = NewWorld();
        var enumerator = world.Query<TestPosition>().GetEnumerator();

        Assert.False(enumerator.MoveNext());
        Assert.True(enumerator.Current.IsNone);
    }

    /// <summary>Querying an unregistered component is a programmer error.</summary>
    [Fact]
    public void Query_requires_a_registered_component()
    {
        var world = NewWorld();

        Assert.Throws<KeyNotFoundException>(() => world.Query<UnregisteredComponent>());
        Assert.Throws<KeyNotFoundException>(() => world.Query<TestPosition, UnregisteredComponent>());
        Assert.Throws<KeyNotFoundException>(() =>
            world.Query<TestPosition, TestVelocity, UnregisteredComponent>());
    }

    /// <summary>Queries read the live table, so writes between enumerations are visible.</summary>
    [Fact]
    public void Queries_reflect_subsequent_structural_changes()
    {
        var world = NewWorld();
        var handle = world.CreateExternal();
        _ = world.Add(handle, new TestPosition(0, 0));

        Assert.Equal([0u], Indices(world.Query<TestPosition>()));

        var second = world.CreateExternal();
        _ = world.Add(second, new TestPosition(1, 1));

        Assert.Equal([0u, 1u], Indices(world.Query<TestPosition>()));
    }

    /// <summary>Warmed queries allocate nothing on the current thread.</summary>
    [Fact]
    public void Queries_do_not_allocate_after_warm_up()
    {
        var world = NewWorld();
        for (var i = 0; i < 64; i++)
        {
            var handle = world.CreateExternal();
            _ = world.Add(handle, new TestPosition(i, i));
            _ = world.Add(handle, new TestVelocity(i, i));
        }

        // Warm through tiered compilation and lazy statics before measuring.
        for (var i = 0; i < 200; i++)
        {
            _ = Consume(world);
        }

        // Tiered JIT can allocate on the measuring thread at promotion boundaries. Two windows with
        // the minimum keeps the per-query churn assertion while excluding that one-time cost.
        var iterated = 0;
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var passIterated = 0;
            for (var i = 0; i < 100; i++)
            {
                passIterated += Consume(world);
            }

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            iterated = passIterated;
        }

        Assert.Equal(6400, iterated);
        Assert.Equal(0, allocated);
    }

    private static int Consume(World world)
    {
        var count = 0;
        foreach (var _ in world.Query<TestPosition, TestVelocity>())
        {
            count++;
        }

        return count;
    }

    private readonly record struct UnregisteredComponent(int Value);
}
