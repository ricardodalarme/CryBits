using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Ecs;

/// <summary>Verifies dirty masks, dirty-index de-duplication, structural records, and clearing.</summary>
public sealed class ChangeSetTests
{
    /// <summary>A repeated mark re-uses the dirty entry and accumulates component bits.</summary>
    [Fact]
    public void Mark_dedupes_indices_and_accumulates_masks()
    {
        var changes = new ChangeSet();

        changes.Mark(3, 1);
        changes.Mark(3, 7);
        changes.Mark(5, 2);

        Assert.Equal(2, changes.DirtyCount);
        Assert.Equal([3, 5], changes.DirtyIndices.ToArray());
        Assert.True(changes.ComponentMask(3).Has(1));
        Assert.True(changes.ComponentMask(3).Has(7));
        Assert.True(changes.ComponentMask(5).Has(2));
        Assert.Equal(2, changes.ComponentMask(3).Count);
    }

    /// <summary>An index that was never marked has an empty mask.</summary>
    [Fact]
    public void Component_mask_is_empty_for_untouched_indices()
    {
        var changes = new ChangeSet();
        changes.Mark(1, 4);

        Assert.True(changes.ComponentMask(0).IsEmpty);
        Assert.True(changes.ComponentMask(99).IsEmpty);
        Assert.True(changes.ComponentMask(-1).IsEmpty);
    }

    /// <summary>Invalid indices and the reserved component id are rejected.</summary>
    [Fact]
    public void Mark_rejects_invalid_arguments()
    {
        var changes = new ChangeSet();

        Assert.Throws<ArgumentOutOfRangeException>(() => changes.Mark(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => changes.Mark(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => changes.Mark(0, 256));
        Assert.Equal(0, changes.DirtyCount);
    }

    /// <summary>Structural records preserve recording order and every field.</summary>
    [Fact]
    public void Structural_changes_preserve_order_and_payload()
    {
        var changes = new ChangeSet();
        var handle = new EntityHandle(4, 2);
        var key = EntityKey.New();
        var spawned = new StructuralChange(StructuralChangeKind.Spawned, handle, key, 0);
        var added = new StructuralChange(StructuralChangeKind.ComponentAdded, handle, key, 5);

        changes.MarkStructural(spawned);
        changes.MarkStructural(added);

        var records = changes.StructuralChanges;
        Assert.Equal(2, records.Length);
        Assert.Equal(StructuralChangeKind.Spawned, records[0].Kind);
        Assert.Equal(handle, records[0].Entity);
        Assert.Equal(key, records[0].Key);
        Assert.Equal(0, records[0].ComponentId);
        Assert.Equal(StructuralChangeKind.ComponentAdded, records[1].Kind);
        Assert.Equal(5, records[1].ComponentId);
        Assert.Equal(0, changes.DirtyCount);
    }

    /// <summary>Clear resets dirty entries, masks, and structural records.</summary>
    [Fact]
    public void Clear_resets_all_tracking()
    {
        var changes = new ChangeSet();
        changes.Mark(2, 1);
        changes.MarkStructural(
            new StructuralChange(StructuralChangeKind.Spawned, new EntityHandle(2, 1), EntityKey.New(), 0)
        );

        changes.Clear();

        Assert.Equal(0, changes.DirtyCount);
        Assert.Empty(changes.DirtyIndices.ToArray());
        Assert.Empty(changes.StructuralChanges.ToArray());
        Assert.True(changes.ComponentMask(2).IsEmpty);

        changes.Mark(2, 3);
        Assert.Equal(1, changes.DirtyCount);
        Assert.True(changes.ComponentMask(2).Has(3));
    }

    /// <summary>Capacity can be reserved for indices that are not marked yet.</summary>
    [Fact]
    public void EnsureCapacity_allows_sparse_high_indices()
    {
        var changes = new ChangeSet();

        changes.EnsureCapacity(1024);
        Assert.Equal(0, changes.DirtyCount);

        changes.Mark(1000, 1);
        Assert.Equal(1, changes.DirtyCount);
        Assert.Equal(1000, changes.DirtyIndices[0]);
        Assert.True(changes.ComponentMask(1000).Has(1));

        Assert.Throws<ArgumentOutOfRangeException>(() => changes.EnsureCapacity(-1));
    }

    /// <summary>Mark grows the tracking arrays on demand without an explicit capacity call.</summary>
    [Fact]
    public void Mark_grows_capacity_without_an_explicit_ensure()
    {
        var changes = new ChangeSet();

        changes.Mark(4096, 5);

        Assert.Equal(1, changes.DirtyCount);
        Assert.Equal(4096, changes.DirtyIndices[0]);
        Assert.True(changes.ComponentMask(4096).Has(5));
        Assert.True(changes.ComponentMask(4095).IsEmpty);
        Assert.True(changes.ComponentMask(4097).IsEmpty);
    }

    /// <summary>Forget drops the mask and swap-removes the index from the dirty set.</summary>
    [Fact]
    public void Forget_clears_the_mask_and_swap_removes_the_index()
    {
        var changes = new ChangeSet();
        changes.Mark(4, 1);
        changes.Mark(9, 2);
        changes.Mark(4, 3);

        changes.Forget(4);

        Assert.Equal(1, changes.DirtyCount);
        Assert.Equal([9], changes.DirtyIndices.ToArray());
        Assert.True(changes.ComponentMask(4).IsEmpty);
        Assert.True(changes.ComponentMask(9).Has(2));

        // Forgetting an index that is not dirty, or lies beyond the capacity, changes nothing.
        changes.Forget(4);
        changes.Forget(1000);
        Assert.Equal(1, changes.DirtyCount);
        Assert.Equal([9], changes.DirtyIndices.ToArray());

        Assert.Throws<ArgumentOutOfRangeException>(() => changes.Forget(-1));
    }

    /// <summary>A forgotten index can be marked again and becomes dirty exactly once.</summary>
    [Fact]
    public void Forget_allows_the_same_index_to_be_marked_again()
    {
        var changes = new ChangeSet();
        changes.Mark(2, 1);
        changes.Forget(2);

        changes.Mark(2, 7);

        Assert.Equal(1, changes.DirtyCount);
        Assert.Equal([2], changes.DirtyIndices.ToArray());
        Assert.Equal(1, changes.ComponentMask(2).Count);
        Assert.True(changes.ComponentMask(2).Has(7));
        Assert.False(changes.ComponentMask(2).Has(1));
    }
}
