using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using System.Reflection;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies sparse-set storage, swap-back removal, revisions, and stale-handle rejection.</summary>
public sealed class ComponentColumnTests
{
    private static World NewWorld()
    {
        var world = new World();
        world.Components.Register<TestPosition>(1);
        world.Components.Register<TestVelocity>(2);
        world.Components.Register<TestHealth>(3);
        return world;
    }

    /// <summary>Adding stores the value, the owner, and a zero revision.</summary>
    [Fact]
    public void Add_stores_value_owner_and_initial_revision()
    {
        var world = NewWorld();
        var handle = world.Create(EntityKey.New());

        Assert.True(world.Add(handle, new TestPosition(7, 9)));

        var column = world.Components.Get<TestPosition>();
        Assert.Equal(1, column.Count);
        Assert.True(column.Has(handle));
        Assert.Equal(new TestPosition(7, 9), column.Read(handle));
        Assert.Equal(0UL, column.Revision(handle));
        Assert.Equal(handle, column.Owners[0]);
        Assert.Equal(new TestPosition(7, 9), column.Values[0]);
    }

    /// <summary>A component can only be added once per slot.</summary>
    [Fact]
    public void Add_rejects_a_duplicate_component()
    {
        var world = NewWorld();
        var handle = world.Create(EntityKey.New());
        var column = world.Components.Get<TestPosition>();
        _ = world.Add(handle, new TestPosition(1, 1));

        Assert.False(world.Add(handle, new TestPosition(2, 2)));
        Assert.IsType<InvalidOperationException>(InvokeInternal(column, "Add", handle, new TestPosition(2, 2)));
        Assert.Equal(1, column.Count);
        Assert.Equal(new TestPosition(1, 1), column.Read(handle));
    }

    /// <summary>None is not a valid column owner.</summary>
    [Fact]
    public void Add_rejects_none()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();

        Assert.False(world.Add(EntityHandle.None, new TestPosition(0, 0)));
        Assert.IsType<ArgumentException>(InvokeInternal(column, "Add", EntityHandle.None, new TestPosition(0, 0)));
        Assert.Equal(0, column.Count);
    }

    /// <summary>Removal swaps the last dense entry into the freed slot and repairs the sparse map.</summary>
    [Fact]
    public void Remove_swaps_back_and_repairs_sparse()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();
        var first = world.Create(EntityKey.New());
        var second = world.Create(EntityKey.New());
        var third = world.Create(EntityKey.New());
        _ = world.Add(first, new TestPosition(10, 10));
        _ = world.Add(second, new TestPosition(20, 20));
        _ = world.Add(third, new TestPosition(30, 30));

        Assert.True(world.Remove<TestPosition>(second));

        Assert.Equal(2, column.Count);
        Assert.False(column.Has(second));
        Assert.Equal(new TestPosition(10, 10), column.Read(first));
        Assert.Equal(new TestPosition(30, 30), column.Read(third));
        Assert.Equal(third, column.Owners[1]);

        Assert.True(world.Add(second, new TestPosition(40, 40)));
        Assert.Equal(new TestPosition(40, 40), column.Read(second));
        Assert.Equal(3, column.Count);
    }

    /// <summary>Removing an absent component is a no-op.</summary>
    [Fact]
    public void Remove_returns_false_when_absent()
    {
        var world = NewWorld();
        var handle = world.Create(EntityKey.New());

        Assert.False(world.Remove<TestPosition>(handle));

        _ = world.Destroy(handle);
        Assert.False(world.Remove<TestPosition>(handle));
        Assert.Equal(0, world.Components.Get<TestPosition>().Count);
    }

    /// <summary>Reading an absent component is a programmer error.</summary>
    [Fact]
    public void Read_throws_when_absent()
    {
        var world = NewWorld();
        var handle = world.Create(EntityKey.New());

        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = world.Read<TestPosition>(handle);
        });
    }

    /// <summary>A stale generation of the same slot never aliases the current owner.</summary>
    [Fact]
    public void Stale_handle_does_not_see_the_component()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();
        var stale = world.Create(EntityKey.New());
        _ = world.Destroy(stale);
        var current = world.CreateExternal();
        _ = world.Add(current, new TestPosition(1, 1));
        Assert.Equal(stale.Index, current.Index);

        Assert.True(column.Has(current));
        Assert.False(column.Has(stale));
        Assert.Equal(0UL, column.Revision(stale));
        Assert.Throws<InvalidOperationException>(() => column.Read(stale));
        Assert.False(world.Remove<TestPosition>(stale));
        Assert.Equal(1, column.Count);
    }

    /// <summary>Revisions are stored per entity and validated on set.</summary>
    [Fact]
    public void Revisions_are_stored_per_entity()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();
        var first = world.Create(EntityKey.New());
        var second = world.Create(EntityKey.New());
        _ = world.Add(first, new TestPosition(1, 1));
        _ = world.Add(second, new TestPosition(2, 2));

        using (var scope = world.Write<TestPosition>(first))
        {
            scope.Value = new TestPosition(3, 3);
        }

        Assert.Equal(1UL, column.Revision(first));
        Assert.Equal(0UL, column.Revision(second));
        Assert.IsType<InvalidOperationException>(
            InvokeInternal(column, "SetRevision", new EntityHandle(9, 1), 1UL));
    }

    /// <summary>Columns grow by doubling and keep every value addressable.</summary>
    [Fact]
    public void Columns_grow_and_keep_every_value_addressable()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();
        var handles = new EntityHandle[300];

        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = world.Create(EntityKey.New());
            Assert.True(world.Add(handles[i], new TestPosition(i, -i)));
        }

        Assert.Equal(300, column.Count);
        for (var i = 0; i < handles.Length; i++)
        {
            Assert.Equal(new TestPosition(i, -i), column.Read(handles[i]));
        }
    }

    /// <summary>Clear removes every owner and value but keeps the column usable.</summary>
    [Fact]
    public void Clear_empties_the_column()
    {
        var world = NewWorld();
        var column = world.Components.Get<TestPosition>();
        var handle = world.Create(EntityKey.New());
        _ = world.Add(handle, new TestPosition(1, 2));

        using (var scope = world.Write<TestPosition>(handle))
        {
            scope.Value = new TestPosition(3, 4);
        }

        Assert.Equal(1UL, column.Revision(handle));

        world.Components.Clear();

        Assert.Equal(0, column.Count);
        Assert.False(column.Has(handle));
        Assert.Equal(0, column.Values.Length);
        Assert.Equal(0, column.Owners.Length);

        var registered = world.Components.Register<TestPosition>(1);
        Assert.True(world.Add(handle, new TestPosition(5, 6)));
        Assert.Equal(new TestPosition(5, 6), registered.Read(handle));
    }

    /// <summary>The non-generic interface exposes identity, count, presence, and revision only.</summary>
    [Fact]
    public void Non_generic_interface_exposes_no_values()
    {
        var world = NewWorld();
        var handle = world.Create(EntityKey.New());
        _ = world.Add(handle, new TestPosition(2, 3));

        IComponentColumn generic = world.Components.Get(1);

        Assert.Equal(1, generic.Id);
        Assert.Equal(typeof(TestPosition), generic.ComponentType);
        Assert.Equal(1, generic.Count);
        Assert.True(generic.Has(handle));
        Assert.Equal(0UL, generic.Revision(handle));

        Assert.True(world.Remove<TestPosition>(handle));
        Assert.Equal(0, generic.Count);
    }

    /// <summary>Invokes an assembly-internal column operation to prove its guard still rejects misuse.</summary>
    private static Exception InvokeInternal(object column, string methodName, params object?[] args)
    {
        var method = typeof(ComponentColumn<TestPosition>)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var exception = Assert.Throws<TargetInvocationException>(() => method.Invoke(column, args));
        return exception.InnerException!;
    }
}
