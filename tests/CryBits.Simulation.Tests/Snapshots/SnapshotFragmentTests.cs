using CryBits.Simulation.Contracts.Snapshots;

namespace CryBits.Simulation.Tests.Snapshots;

/// <summary>
/// Verifies the fragment invariants the reassembly step depends on: a fragment belongs to a non-empty
/// set and its index is inside that set.
/// </summary>
public sealed class SnapshotFragmentTests
{
    /// <summary>A single-fragment set is the degenerate but valid case.</summary>
    [Fact]
    public void A_single_fragment_set_is_valid()
    {
        var fragment = new SnapshotFragment(5, 0, 1, new byte[] { 1 });

        Assert.Equal(5u, fragment.SnapshotSequence);
        Assert.Equal(0, fragment.FragmentIndex);
        Assert.Equal(1, fragment.FragmentCount);
    }

    /// <summary>The last fragment of a multi-fragment set is its index minus one.</summary>
    [Fact]
    public void The_last_fragment_is_accepted()
    {
        var fragment = new SnapshotFragment(5, 2, 3, new byte[] { 1, 2 });

        Assert.Equal(2, fragment.FragmentIndex);
        Assert.Equal(3, fragment.FragmentCount);
    }

    /// <summary>A fragment set without fragments is not a snapshot.</summary>
    [Fact]
    public void A_zero_fragment_count_is_rejected()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new SnapshotFragment(5, 0, 0, ReadOnlyMemory<byte>.Empty));

        Assert.Equal("fragmentCount", exception.ParamName);
    }

    /// <summary>An index at or past the count does not name a fragment of the set.</summary>
    [Fact]
    public void An_index_at_or_past_the_count_is_rejected()
    {
        Assert.Equal(
            "fragmentIndex",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SnapshotFragment(5, 3, 3, ReadOnlyMemory<byte>.Empty)).ParamName);

        Assert.Equal(
            "fragmentIndex",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SnapshotFragment(5, 4, 3, ReadOnlyMemory<byte>.Empty)).ParamName);
    }

    /// <summary>The payload bytes and the snapshot sequence are preserved.</summary>
    [Fact]
    public void The_payload_and_sequence_are_preserved()
    {
        var payload = new byte[] { 4, 5, 6, 7 };
        var fragment = new SnapshotFragment(41, 1, 2, payload);

        Assert.Equal(41u, fragment.SnapshotSequence);
        Assert.Equal(payload, fragment.Payload.ToArray());
    }

    /// <summary>Values that differ only in their set position are different fragments.</summary>
    [Fact]
    public void Fragments_of_the_same_set_compare_by_position()
    {
        var first = new SnapshotFragment(9, 0, 2, ReadOnlyMemory<byte>.Empty);
        var second = new SnapshotFragment(9, 1, 2, ReadOnlyMemory<byte>.Empty);

        Assert.NotEqual(first, second);
    }
}
