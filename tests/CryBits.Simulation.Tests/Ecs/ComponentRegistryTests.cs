using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies explicit component registration, lookup, and duplicate rejection.</summary>
public sealed class ComponentRegistryTests
{
    /// <summary>Registration creates an empty column with the requested identity and type.</summary>
    [Fact]
    public void Register_creates_an_empty_column()
    {
        var registry = new ComponentRegistry();

        var column = registry.Register<TestPosition>(1);

        Assert.Equal(1, column.Id);
        Assert.Equal(typeof(TestPosition), column.ComponentType);
        Assert.Equal(0, column.Count);
        Assert.Same(column, registry.Get<TestPosition>());
        Assert.Same(column, registry.Get(1));
    }

    /// <summary>Lookup by an unregistered type or id fails loudly.</summary>
    [Fact]
    public void Lookup_of_an_unregistered_component_throws()
    {
        var registry = new ComponentRegistry();

        Assert.Throws<KeyNotFoundException>(() => registry.Get<TestPosition>());
        Assert.Throws<KeyNotFoundException>(() => registry.Get(7));
    }

    /// <summary>TryGet reports presence without throwing.</summary>
    [Fact]
    public void TryGet_reports_presence()
    {
        var registry = new ComponentRegistry();
        var column = registry.Register<TestVelocity>(2);

        Assert.True(registry.TryGet<TestVelocity>(out var found));
        Assert.Same(column, found);

        Assert.False(registry.TryGet<TestPosition>(out var missing));
        Assert.Null(missing);
    }

    /// <summary>A component id can only be registered once.</summary>
    [Fact]
    public void Register_rejects_a_duplicate_id()
    {
        var registry = new ComponentRegistry();
        registry.Register<TestPosition>(1);

        Assert.Throws<InvalidOperationException>(() => registry.Register<TestVelocity>(1));
    }

    /// <summary>A component type can only be registered once, even under another id.</summary>
    [Fact]
    public void Register_rejects_a_duplicate_type()
    {
        var registry = new ComponentRegistry();
        registry.Register<TestPosition>(1);

        Assert.Throws<InvalidOperationException>(() => registry.Register<TestPosition>(2));
    }

    /// <summary>Zero and ids beyond the signature bitset are rejected.</summary>
    [Fact]
    public void Register_rejects_reserved_and_out_of_range_ids()
    {
        var registry = new ComponentRegistry();

        Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register<TestPosition>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.Register<TestVelocity>(256));
        Assert.Empty(registry.All);
    }

    /// <summary>All columns are exposed in registration order and as a read-only collection.</summary>
    [Fact]
    public void All_is_ordered_and_read_only()
    {
        var registry = new ComponentRegistry();
        registry.Register<TestPosition>(1);
        registry.Register<TestVelocity>(2);
        registry.Register<TestHealth>(3);

        var ids = new List<ushort>();
        foreach (var column in registry.All)
        {
            ids.Add(column.Id);
        }

        Assert.Equal([1, 2, 3], ids);
        Assert.False(registry.All is List<IComponentColumn>);
    }

    /// <summary>Clear removes every registration and empties the columns.</summary>
    [Fact]
    public void Clear_removes_registrations_and_values()
    {
        var world = new World();
        var column = world.Components.Register<TestPosition>(1);
        var handle = world.Create(EntityKey.New());
        _ = world.Add(handle, new TestPosition(5, 5));

        world.Components.Clear();

        Assert.Empty(world.Components.All);
        Assert.False(world.Components.TryGet<TestPosition>(out _));
        Assert.Equal(0, column.Count);
        Assert.Throws<KeyNotFoundException>(() => world.Components.Get(1));
    }

    /// <summary>A cleared registry can be re-registered, and adds before registration fail loudly.</summary>
    [Fact]
    public void Clear_then_register_allows_reuse_and_add_before_registration_throws()
    {
        var world = new World();
        world.Components.Register<TestPosition>(1);
        var handle = world.Create(EntityKey.New());

        world.Components.Clear();

        Assert.Throws<KeyNotFoundException>(() => world.Add(handle, new TestPosition(1, 1)));

        var column = world.Components.Register<TestPosition>(1);

        Assert.Equal(0, column.Count);
        Assert.True(world.Add(handle, new TestPosition(1, 1)));
        Assert.Equal(1, column.Count);
    }
}
