using CryBits.Content.Maps;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the immutable 1024-bit chunk collision mask.</summary>
public sealed class CollisionMaskTests
{
    /// <summary>The empty mask blocks nothing.</summary>
    [Fact]
    public void Empty_mask_blocks_nothing()
    {
        var mask = CollisionMask.Empty;

        Assert.Equal(0, mask.Count);
        Assert.False(mask.IsBlocked(0, 0));
        Assert.False(mask.IsBlocked(31, 31));
        Assert.False(mask.IsBlocked(17, 9));
    }

    /// <summary>Every corner sets, reads, and clears independently.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(31, 0, 0, 31)]
    [InlineData(0, 31, 15, 32)]
    [InlineData(31, 31, 15, 63)]
    public void Corners_set_read_and_clear(int x, int y, int expectedWord, int expectedBit)
    {
        var blocked = CollisionMask.Empty.WithBlocked(x, y, true);

        Assert.True(blocked.IsBlocked(x, y));
        Assert.Equal(1, blocked.Count);

        Span<ulong> words = stackalloc ulong[CollisionMask.WordCount];
        blocked.WriteTo(words);
        Assert.Equal(1UL << expectedBit, words[expectedWord]);

        var cleared = blocked.WithBlocked(x, y, false);
        Assert.False(cleared.IsBlocked(x, y));
        Assert.Equal(0, cleared.Count);
    }

    /// <summary>Setting one corner leaves the other corners walkable.</summary>
    [Fact]
    public void Corners_do_not_alias_each_other()
    {
        var mask = CollisionMask.Empty
            .WithBlocked(0, 0, true)
            .WithBlocked(31, 0, true)
            .WithBlocked(0, 31, true)
            .WithBlocked(31, 31, true);

        Assert.Equal(4, mask.Count);
        Assert.True(mask.IsBlocked(0, 0));
        Assert.True(mask.IsBlocked(31, 0));
        Assert.True(mask.IsBlocked(0, 31));
        Assert.True(mask.IsBlocked(31, 31));
        Assert.False(mask.IsBlocked(1, 0));
        Assert.False(mask.IsBlocked(0, 1));
        Assert.False(mask.IsBlocked(30, 31));
        Assert.False(mask.IsBlocked(31, 30));
    }

    /// <summary>Blocking a tile never mutates the source mask.</summary>
    [Fact]
    public void With_blocked_returns_a_new_mask()
    {
        var original = CollisionMask.Empty;
        var blocked = original.WithBlocked(5, 7, true);

        Assert.NotSame(original, blocked);
        Assert.False(original.IsBlocked(5, 7));
        Assert.True(blocked.IsBlocked(5, 7));
        Assert.Equal(0, original.Count);
        Assert.Equal(1, blocked.Count);
    }

    /// <summary>A write that does not change the mask returns the same instance.</summary>
    [Fact]
    public void With_blocked_is_idempotent()
    {
        var blocked = CollisionMask.Empty.WithBlocked(3, 4, true);

        Assert.Same(blocked, blocked.WithBlocked(3, 4, true));
        Assert.Same(CollisionMask.Empty, CollisionMask.Empty.WithBlocked(3, 4, false));
    }

    /// <summary>Out-of-range coordinates are rejected on read and write.</summary>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(32, 0)]
    [InlineData(0, 32)]
    [InlineData(int.MinValue, int.MinValue)]
    public void Out_of_range_coordinates_are_rejected(int x, int y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CollisionMask.Empty.IsBlocked(x, y));
        Assert.Throws<ArgumentOutOfRangeException>(() => CollisionMask.Empty.WithBlocked(x, y, true));
    }

    /// <summary>A mask requires exactly 16 words.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(17)]
    public void Constructor_rejects_wrong_word_count(int count)
    {
        var words = new ulong[count];
        Assert.Throws<ArgumentException>(() => new CollisionMask([.. words]));
    }

    /// <summary>A sparse word set reads back at the expected tiles.</summary>
    [Fact]
    public void Words_map_to_row_major_tile_bits()
    {
        var words = new ulong[CollisionMask.WordCount];
        words[0] = 0b101;
        words[15] = 1UL << 32;

        var mask = new CollisionMask([.. words]);

        Assert.Equal(3, mask.Count);
        Assert.True(mask.IsBlocked(0, 0));
        Assert.False(mask.IsBlocked(1, 0));
        Assert.True(mask.IsBlocked(2, 0));
        Assert.True(mask.IsBlocked(0, 31));
    }

    /// <summary>Writing the mask fills the destination and rejects short spans.</summary>
    [Fact]
    public void Write_to_copies_every_word()
    {
        var mask = CollisionMask.Empty.WithBlocked(9, 4, true); // local index 137 -> word 2, bit 9

        Span<ulong> words = stackalloc ulong[CollisionMask.WordCount];
        mask.WriteTo(words);

        Assert.Equal(1UL << 9, words[2]);
        Assert.Equal(0UL, words[0]);

        var tooSmall = new ulong[CollisionMask.WordCount - 1];
        Assert.Throws<ArgumentException>(() => mask.WriteTo(tooSmall));
    }

    /// <summary>The empty mask writes only zero words.</summary>
    [Fact]
    public void Empty_mask_writes_zero_words()
    {
        Span<ulong> words = stackalloc ulong[CollisionMask.WordCount];
        words[3] = ulong.MaxValue;
        CollisionMask.Empty.WriteTo(words);

        foreach (var word in words)
        {
            Assert.Equal(0UL, word);
        }
    }
}
