using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using System.Reflection;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>
/// Verifies that the ECS core never exposes mutable storage: no public arrays, no mutable component
/// references outside a write scope, and no settable column properties.
/// </summary>
public sealed class EncapsulationTests
{
    /// <summary>No public method of a component column returns a writable by-reference value.</summary>
    [Fact]
    public void Component_columns_expose_only_read_only_references()
    {
        foreach (var method in typeof(ComponentColumn<>).GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!method.ReturnType.IsByRef)
            {
                continue;
            }

            var readOnly = method.ReturnParameter
                .GetCustomAttributes(inherit: false)
                .Any(attribute => attribute.GetType().FullName == "System.Runtime.CompilerServices.IsReadOnlyAttribute");

            Assert.True(readOnly, $"{method.Name} returns a writable by-reference value.");
        }
    }

    /// <summary>A column has no public settable property, indexer, or field.</summary>
    [Fact]
    public void Component_columns_expose_no_mutable_members()
    {
        Assert.Empty(typeof(ComponentColumn<>).GetFields(BindingFlags.Public | BindingFlags.Instance));

        foreach (var property in typeof(ComponentColumn<>).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.False(property.CanWrite, $"{property.Name} has a public setter.");
            Assert.Empty(property.GetIndexParameters());
        }
    }

    /// <summary>Entity signatures are returned by value and no table array is public.</summary>
    [Fact]
    public void Entity_table_exposes_no_mutable_storage()
    {
        Assert.Empty(typeof(EntityTable).GetFields(BindingFlags.Public | BindingFlags.Instance));

        var signature = typeof(EntityTable).GetMethod(nameof(EntityTable.Signature))!;
        Assert.False(signature.ReturnType.IsByRef);

        foreach (var property in typeof(EntityTable).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.False(property.PropertyType.IsArray, $"{property.Name} exposes an array.");
        }
    }

    /// <summary>The world exposes no public fields and no array-valued properties.</summary>
    [Fact]
    public void World_exposes_no_public_storage()
    {
        Assert.Empty(typeof(World).GetFields(BindingFlags.Public | BindingFlags.Instance));

        foreach (var property in typeof(World).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.False(property.PropertyType.IsArray, $"{property.Name} exposes an array.");
        }
    }

    /// <summary>Change tracking is exposed through read-only spans only.</summary>
    [Fact]
    public void Change_set_exposes_read_only_spans()
    {
        var dirty = typeof(ChangeSet).GetProperty(nameof(ChangeSet.DirtyIndices))!;
        var structural = typeof(ChangeSet).GetProperty(nameof(ChangeSet.StructuralChanges))!;

        Assert.True(dirty.PropertyType.IsGenericType);
        Assert.Equal(typeof(ReadOnlySpan<>), dirty.PropertyType.GetGenericTypeDefinition());
        Assert.True(structural.PropertyType.IsGenericType);
        Assert.Equal(typeof(ReadOnlySpan<>), structural.PropertyType.GetGenericTypeDefinition());
        Assert.True(typeof(World).GetProperty(nameof(World.Revision))!.CanRead);
        Assert.False(typeof(World).GetProperty(nameof(World.Revision))!.CanWrite);
    }

    /// <summary>Column mutators are assembly-internal; only reads and diagnostics stay public.</summary>
    [Fact]
    public void Column_mutators_are_not_publicly_callable()
    {
        var publicMethods = typeof(ComponentColumn<>)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain("Add", publicMethods);
        Assert.DoesNotContain("Remove", publicMethods);
        Assert.DoesNotContain("Clear", publicMethods);
        Assert.DoesNotContain("SetRevision", publicMethods);
        Assert.DoesNotContain("GetRef", publicMethods);

        Assert.Contains(nameof(ComponentColumn<TestPosition>.Read), publicMethods);
        Assert.Contains(nameof(ComponentColumn<TestPosition>.Has), publicMethods);
        Assert.Contains(nameof(ComponentColumn<TestPosition>.Revision), publicMethods);
    }

    /// <summary>Entity-table mutators are assembly-internal; read and diagnostic surfaces stay public.</summary>
    [Fact]
    public void Entity_table_mutators_are_not_publicly_callable()
    {
        var publicMethods = typeof(EntityTable)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain("Create", publicMethods);
        Assert.DoesNotContain("Destroy", publicMethods);
        Assert.DoesNotContain("AddToSignature", publicMethods);
        Assert.DoesNotContain("RemoveFromSignature", publicMethods);

        Assert.Contains(nameof(EntityTable.TryGetHandle), publicMethods);
        Assert.Contains(nameof(EntityTable.Signature), publicMethods);
        Assert.Contains(nameof(EntityTable.IsAlive), publicMethods);
    }

    /// <summary>The non-generic column interface carries no mutator at all.</summary>
    [Fact]
    public void Non_generic_column_interface_is_read_only()
    {
        var publicMethods = typeof(IComponentColumn)
            .GetMethods()
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain("Remove", publicMethods);
        Assert.DoesNotContain("Clear", publicMethods);
        Assert.Contains(nameof(IComponentColumn.Has), publicMethods);
        Assert.Contains(nameof(IComponentColumn.Revision), publicMethods);
    }

    /// <summary>Entity creation is explicit: a deterministic key or the named ingress factory.</summary>
    [Fact]
    public void World_creation_requires_a_key_or_the_external_factory()
    {
        Assert.NotNull(typeof(World).GetMethod(nameof(World.Create), [typeof(EntityKey)]));
        Assert.Null(typeof(World).GetMethod(nameof(World.Create), Type.EmptyTypes));
        Assert.NotNull(typeof(World).GetMethod(nameof(World.CreateExternal), Type.EmptyTypes));
    }

    /// <summary>Tick advancement is internal so the public surface stays get-only.</summary>
    [Fact]
    public void World_tick_advancement_is_not_public()
    {
        var publicMethods = typeof(World)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain("AdvanceTick", publicMethods);
        Assert.False(typeof(World).GetProperty(nameof(World.Tick))!.CanWrite);
    }
}
