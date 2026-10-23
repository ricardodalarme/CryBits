using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies sparse-set storage, swap-back removal, revisions, and stale-handle rejection.</summary>
public sealed class ComponentColumnTests
{
    private static ComponentColumn<TestPosition> NewColumn() =>
        new ComponentRegistry().Register<TestPosition>(1);

    /// <summary>Adding stores the value, the owner, and a zero revision.</summary>
    [Fact]
    public void Add_stores_value_owner_and_initial_revision()
    {
        var column = NewColumn();
        var handle = new EntityHandle(3, 1);

        column.Add(handle, new TestPosition(7, 9));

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
        var column = NewColumn();
        var handle = new EntityHandle(0, 1);
        column.Add(handle, new TestPosition(1, 1));

        Assert.Throws<InvalidOperationException>(() => column.Add(handle, new TestPosition(2, 2)));
        Assert.Equal(1, column.Count);
    }

    /// <summary>None is not a valid column owner.</summary>
    [Fact]
    public void Add_rejects_none()
    {
        var column = NewColumn();

        Assert.Throws<ArgumentException>(() => column.Add(EntityHandle.None, new TestPosition(0, 0)));
    }

    /// <summary>Removal swaps the last dense entry into the freed slot and repairs the sparse map.</summary>
    [Fact]
    public void Remove_swaps_back_and_repairs_sparse()
    {
        var column = NewColumn();
        var first = new EntityHandle(0, 1);
        var second = new EntityHandle(1, 1);
        var third = new EntityHandle(2, 1);
        column.Add(first, new TestPosition(10, 10));
        column.Add(second, new TestPosition(20, 20));
        column.Add(third, new TestPosition(30, 30));

        Assert.True(column.Remove(second));

        Assert.Equal(2, column.Count);
        Assert.False(column.Has(second));
        Assert.Equal(new TestPosition(10, 10), column.Read(first));
        Assert.Equal(new TestPosition(30, 30), column.Read(third));
        Assert.Equal(third, column.Owners[1]);

        column.Add(second, new TestPosition(40, 40));
        Assert.Equal(new TestPosition(40, 40), column.Read(second));
        Assert.Equal(3, column.Count);
    }

    /// <summary>Removing an absent component is a no-op.</summary>
    [Fact]
    public void Remove_returns_false_when_absent()
    {
        var column = NewColumn();

        Assert.False(column.Remove(new EntityHandle(0, 1)));
        Assert.False(column.Remove(EntityHandle.None));
        Assert.Equal(0, column.Count);
    }

    /// <summary>Reading an absent component is a programmer error.</summary>
    [Fact]
    public void Read_throws_when_absent()
    {
        var column = NewColumn();

        Assert.Throws<InvalidOperationException>(() => column.Read(new EntityHandle(0, 1)));
    }

    /// <summary>A stale generation of the same slot never aliases the current owner.</summary>
    [Fact]
    public void Stale_handle_does_not_see_the_component()
    {
        var column = NewColumn();
        var current = new EntityHandle(5, 2);
        column.Add(current, new TestPosition(1, 1));
        var stale = new EntityHandle(5, 1);

        Assert.True(column.Has(current));
        Assert.False(column.Has(stale));
        Assert.Equal(0UL, column.Revision(stale));
        Assert.Throws<InvalidOperationException>(() => column.Read(stale));
        Assert.False(column.Remove(stale));
        Assert.Equal(1, column.Count);
    }

    /// <summary>Revisions are stored per entity and validated on set.</summary>
    [Fact]
    public void Revisions_are_stored_per_entity()
    {
        var column = NewColumn();
        var first = new EntityHandle(0, 1);
        var second = new EntityHandle(1, 1);
        column.Add(first, new TestPosition(1, 1));
        column.Add(second, new TestPosition(2, 2));

        column.SetRevision(first, 42);

        Assert.Equal(42UL, column.Revision(first));
        Assert.Equal(0UL, column.Revision(second));
        Assert.Throws<InvalidOperationException>(() => column.SetRevision(new EntityHandle(9, 1), 1));
    }

    /// <summary>Columns grow by doubling and keep every value addressable.</summary>
    [Fact]
    public void Columns_grow_and_keep_every_value_addressable()
    {
        var column = NewColumn();

        for (var i = 0; i < 300; i++)
        {
            column.Add(new EntityHandle((uint)i, 1), new TestPosition(i, -i));
        }

        Assert.Equal(300, column.Count);
        for (var i = 0; i < 300; i++)
        {
            Assert.Equal(new TestPosition(i, -i), column.Read(new EntityHandle((uint)i, 1)));
        }
    }

    /// <summary>Clear removes every owner and value but keeps the column usable.</summary>
    [Fact]
    public void Clear_empties_the_column()
    {
        var column = NewColumn();
        var handle = new EntityHandle(0, 1);
        column.Add(handle, new TestPosition(1, 2));
        column.SetRevision(handle, 7);

        column.Clear();

        Assert.Equal(0, column.Count);
        Assert.False(column.Has(handle));
        Assert.Equal(0, column.Values.Length);
        Assert.Equal(0, column.Owners.Length);

        column.Add(handle, new TestPosition(3, 4));
        Assert.Equal(new TestPosition(3, 4), column.Read(handle));
    }

    /// <summary>The non-generic interface exposes identity, count, presence, and removal only.</summary>
    [Fact]
    public void Non_generic_interface_exposes_no_values()
    {
        var registry = new ComponentRegistry();
        var column = registry.Register<TestPosition>(4);
        var handle = new EntityHandle(1, 1);
        column.Add(handle, new TestPosition(2, 3));

        IComponentColumn generic = registry.Get(4);

        Assert.Equal(4, generic.Id);
        Assert.Equal(typeof(TestPosition), generic.ComponentType);
        Assert.Equal(1, generic.Count);
        Assert.True(generic.Has(handle));
        Assert.True(generic.Remove(handle));
        Assert.Equal(0, generic.Count);
    }
}
