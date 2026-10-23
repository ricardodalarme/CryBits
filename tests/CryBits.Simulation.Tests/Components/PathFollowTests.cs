using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies the packed path component across both words and every boundary.</summary>
public sealed class PathFollowTests
{
    /// <summary>A default path is empty, already complete, and consumes nothing.</summary>
    [Fact]
    public void Default_path_is_complete()
    {
        var path = default(PathFollow);

        Assert.Equal(0, (int)path.Length);
        Assert.Equal(0, (int)path.Index);
        Assert.Equal(0, path.Remaining);
        Assert.True(path.IsComplete);
        Assert.Equal(PathFollow.Empty, path);
        Assert.Throws<ArgumentOutOfRangeException>(() => path.GetStep(0));
        Assert.Equal(path, path.Advance());
    }

    /// <summary>Paths of 0, 1, 32, 63, and 64 steps round-trip every cardinal direction.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(63)]
    [InlineData(64)]
    public void Paths_round_trip(int length)
    {
        var steps = CreatePath(length);
        var path = PathFollow.Empty.WithPath(steps);

        Assert.Equal(length, (int)path.Length);
        Assert.Equal(0, (int)path.Index);
        Assert.Equal(length, path.Remaining);
        Assert.Equal(length == 0, path.IsComplete);

        for (var step = 0; step < length; step++)
        {
            Assert.Equal(steps[step], path.GetStep(step));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => path.GetStep(length));
        Assert.Throws<ArgumentOutOfRangeException>(() => path.GetStep(-1));
    }

    /// <summary>The first 32 steps live in the first word and the remainder in the second.</summary>
    [Fact]
    public void Steps_split_on_the_word_boundary()
    {
        var steps = new Direction[33];
        Array.Fill(steps, Direction.Right);

        var thirtyThree = PathFollow.Empty.WithPath(steps);

        // Direction.Right is the second cardinal direction, so its two-bit code is one.
        Assert.Equal(0x5555_5555_5555_5555UL, thirtyThree.Steps0);
        Assert.Equal(0x1UL, thirtyThree.Steps1);
        Assert.Equal(Direction.Right, thirtyThree.GetStep(31));
        Assert.Equal(Direction.Right, thirtyThree.GetStep(32));

        var thirtyTwo = PathFollow.Empty.WithPath(steps.AsSpan(0, 32));

        Assert.Equal(0x5555_5555_5555_5555UL, thirtyTwo.Steps0);
        Assert.Equal(0UL, thirtyTwo.Steps1);
    }

    /// <summary>The two-bit codes for Down and Left are exact and in traversal order.</summary>
    [Fact]
    public void Golden_codes_for_down_and_left()
    {
        var path = PathFollow.Empty.WithPath([Direction.Down, Direction.Left]);

        // Up = 0, Right = 1, Down = 2, Left = 3, packed low bits first.
        Assert.Equal(0b1110UL, path.Steps0);
        Assert.Equal(0UL, path.Steps1);
        Assert.Equal(Direction.Down, path.GetStep(0));
        Assert.Equal(Direction.Left, path.GetStep(1));
    }

    /// <summary>A step at or beyond index 32 is packed in the second word.</summary>
    [Fact]
    public void Golden_codes_past_the_first_word()
    {
        var steps = new Direction[64];
        Array.Fill(steps, Direction.Up);
        steps[32] = Direction.Left;
        steps[63] = Direction.Down;

        var path = PathFollow.Empty.WithPath(steps);

        Assert.Equal(0UL, path.Steps0);
        Assert.Equal(0x8000_0000_0000_0003UL, path.Steps1);
        Assert.Equal(Direction.Left, path.GetStep(32));
        Assert.Equal(Direction.Down, path.GetStep(63));
        Assert.Equal(Direction.Up, path.GetStep(31));
    }

    /// <summary>Advancing across the word boundary keeps the next step addressable.</summary>
    [Fact]
    public void Advance_crosses_the_word_boundary()
    {
        var steps = CreatePath(40);
        var path = PathFollow.Empty.WithPath(steps);

        for (var consumed = 0; consumed < 33; consumed++)
        {
            path = path.Advance();
        }

        Assert.Equal(33, (int)path.Index);
        Assert.Equal(7, path.Remaining);
        Assert.Equal(steps[33], path.GetStep(path.Index));
        Assert.Equal(steps[32], path.GetStep(32));
        Assert.Throws<ArgumentOutOfRangeException>(() => path.GetStep(40));
    }

    /// <summary>The packed constructor accepts the exact 64/64 boundary and rejects one past it.</summary>
    [Fact]
    public void Packed_constructor_accepts_the_exact_capacity_boundary()
    {
        var full = new PathFollow(ulong.MaxValue, ulong.MaxValue, PathFollow.Capacity, PathFollow.Capacity);

        Assert.Equal(PathFollow.Capacity, (int)full.Length);
        Assert.Equal(PathFollow.Capacity, (int)full.Index);
        Assert.Equal(0, full.Remaining);
        Assert.True(full.IsComplete);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PathFollow(0, 0, PathFollow.Capacity, PathFollow.Capacity + 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PathFollow(0, 0, PathFollow.Capacity + 1, 0));
    }

    /// <summary>Packed bits beyond the valid length are part of the value and break equality.</summary>
    [Fact]
    public void Dirty_unused_bits_are_not_equal()
    {
        var clean = PathFollow.Empty.WithPath([Direction.Up]);
        var dirty = new PathFollow(clean.Steps0 | (1UL << 60), clean.Steps1, clean.Length, clean.Index);

        Assert.Equal(clean.GetStep(0), dirty.GetStep(0));
        Assert.NotEqual(clean, dirty);
        Assert.NotEqual(clean.GetHashCode(), dirty.GetHashCode());
    }

    /// <summary>A path restored from its packed words is identical to the encoded path.</summary>
    [Fact]
    public void Packed_words_restore_a_path()
    {
        var encoded = PathFollow.Empty.WithPath(CreatePath(64));
        var restored = new PathFollow(encoded.Steps0, encoded.Steps1, encoded.Length, encoded.Index);

        Assert.Equal(encoded, restored);
        Assert.Equal(encoded.GetStep(63), restored.GetStep(63));
    }

    /// <summary>Advancing consumes one step at a time and stops at the end.</summary>
    [Fact]
    public void Advance_consumes_steps()
    {
        var steps = CreatePath(3);
        var path = PathFollow.Empty.WithPath(steps);

        for (var consumed = 0; consumed < steps.Length; consumed++)
        {
            Assert.Equal(steps.Length - consumed, path.Remaining);
            Assert.False(path.IsComplete);
            Assert.Equal(steps[consumed], path.GetStep(path.Index));

            path = path.Advance();
        }

        Assert.Equal(steps.Length, (int)path.Index);
        Assert.Equal(0, path.Remaining);
        Assert.True(path.IsComplete);
        Assert.Equal(path, path.Advance());
    }

    /// <summary>Replacing the path rewinds it to the first step.</summary>
    [Fact]
    public void Replacing_the_path_rewinds_it()
    {
        var path = PathFollow.Empty.WithPath(CreatePath(4)).Advance().Advance();

        Assert.Equal(2, (int)path.Index);

        var replaced = path.WithPath(CreatePath(2));

        Assert.Equal(0, (int)replaced.Index);
        Assert.Equal(2, (int)replaced.Length);
        Assert.Equal(2, replaced.Remaining);
    }

    /// <summary>More than <see cref="PathFollow.Capacity"/> steps are rejected.</summary>
    [Fact]
    public void Too_many_steps_are_rejected()
    {
        var tooLong = CreatePath(PathFollow.Capacity + 1);

        Assert.Throws<ArgumentException>(() => PathFollow.Empty.WithPath(tooLong));
    }

    /// <summary>An invalid packed length or index is rejected.</summary>
    [Fact]
    public void Invalid_packed_length_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathFollow(0, 0, 65, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathFollow(0, 0, 255, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathFollow(0, 0, 2, 3));
    }

    /// <summary>A path step must be a cardinal direction.</summary>
    [Fact]
    public void Non_cardinal_directions_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PathFollow.Empty.WithPath([Direction.None]));
        Assert.Throws<ArgumentException>(() => PathFollow.Empty.WithPath([Direction.Up, (Direction)9]));
    }

    private static Direction[] CreatePath(int length)
    {
        var path = new Direction[length];

        for (var step = 0; step < length; step++)
        {
            path[step] = (Direction)((step % 4) + 1);
        }

        return path;
    }
}
