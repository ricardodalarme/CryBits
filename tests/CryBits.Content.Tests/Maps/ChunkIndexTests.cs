using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the immutable, sorted chunk manifest.</summary>
public sealed class ChunkIndexTests
{
    /// <summary>The empty index has no entries.</summary>
    [Fact]
    public void Empty_index_has_no_entries()
    {
        var index = ChunkIndex.Empty;

        Assert.Equal(0, index.Count);
        Assert.True(index.All.IsEmpty);
        Assert.False(index.Contains(new ChunkCoord(0, 0)));
        Assert.False(index.TryGet(new ChunkCoord(0, 0), out var hash));
        Assert.Equal(ContentHash.Empty, hash);
    }

    /// <summary>Entries iterate by X and then Y regardless of input order, including negatives.</summary>
    [Fact]
    public void Entries_are_sorted_by_coordinate()
    {
        ChunkEntry[] input =
        [
            new(new ChunkCoord(1, 1), ContentHash.FromUtf8("d")),
            new(new ChunkCoord(0, 0), ContentHash.FromUtf8("b")),
            new(new ChunkCoord(0, 2), ContentHash.FromUtf8("c")),
            new(new ChunkCoord(-1, 0), ContentHash.FromUtf8("a")),
            new(new ChunkCoord(0, -1), ContentHash.FromUtf8("e")),
        ];

        var index = new ChunkIndex(input);

        ChunkCoord[] expected =
        [
            new ChunkCoord(-1, 0),
            new ChunkCoord(0, -1),
            new ChunkCoord(0, 0),
            new ChunkCoord(0, 2),
            new ChunkCoord(1, 1),
        ];

        Assert.Equal(5, index.Count);
        Assert.Equal(expected, index.All.ToArray().Select(entry => entry.Coord));
    }

    /// <summary>Lookup returns the hash stored for a coordinate.</summary>
    [Fact]
    public void Lookup_returns_the_stored_hash()
    {
        var expected = ContentHash.FromUtf8("chunk");
        var index = new ChunkIndex([new ChunkEntry(new ChunkCoord(4, -7), expected)]);

        Assert.True(index.Contains(new ChunkCoord(4, -7)));
        Assert.True(index.TryGet(new ChunkCoord(4, -7), out var hash));
        Assert.Equal(expected, hash);
        Assert.False(index.Contains(new ChunkCoord(-7, 4)));
        Assert.False(index.TryGet(new ChunkCoord(-7, 4), out var missing));
        Assert.Equal(ContentHash.Empty, missing);
    }

    /// <summary>Duplicate coordinates are rejected even with the same hash.</summary>
    [Fact]
    public void Duplicate_coordinates_are_rejected()
    {
        var hash = ContentHash.FromUtf8("chunk");
        ChunkEntry[] entries =
        [
            new(new ChunkCoord(2, 3), hash),
            new(new ChunkCoord(2, 3), hash),
        ];

        Assert.Throws<ArgumentException>(() => new ChunkIndex(entries));
    }

    /// <summary>Duplicate coordinates are rejected when their hashes disagree.</summary>
    [Fact]
    public void Duplicate_coordinates_with_different_hashes_are_rejected()
    {
        ChunkEntry[] entries =
        [
            new(new ChunkCoord(-4, 5), ContentHash.FromUtf8("first")),
            new(new ChunkCoord(-4, 5), ContentHash.FromUtf8("second")),
        ];

        Assert.Throws<ArgumentException>(() => new ChunkIndex(entries));
    }

    /// <summary>Distinct coordinates sharing an axis are not duplicates.</summary>
    [Fact]
    public void Coordinates_differing_on_one_axis_are_distinct()
    {
        var index = new ChunkIndex(
        [
            new ChunkEntry(new ChunkCoord(2, 3), ContentHash.FromUtf8("a")),
            new ChunkEntry(new ChunkCoord(3, 2), ContentHash.FromUtf8("b")),
            new ChunkEntry(new ChunkCoord(2, 2), ContentHash.FromUtf8("c")),
        ]);

        Assert.Equal(3, index.Count);
    }

    /// <summary>A null entry sequence is rejected.</summary>
    [Fact]
    public void Null_entries_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new ChunkIndex(null!));
    }
}
