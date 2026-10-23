using CryBits.Core.Collections;

namespace CryBits.Core.Tests.Collections;

public sealed class BitSet256Tests
{
    [Fact]
    public void Default_IsEmpty()
    {
        var set = default(BitSet256);

        Assert.True(set.IsEmpty);
        Assert.Equal(0, set.Count);
        Assert.Empty(Enumerate(set));
    }

    [Fact]
    public void SetAndHas_WorkAcrossWordBoundaries()
    {
        int[] indices = [0, 1, 62, 63, 64, 65, 126, 127, 128, 129, 190, 191, 192, 193, 254, 255];
        var set = new BitSet256();

        foreach (var index in indices)
        {
            set.Set(index);
        }

        foreach (var index in indices)
        {
            Assert.True(set.Has(index));
        }

        Assert.Equal(indices.Length, set.Count);
        Assert.False(set.IsEmpty);

        for (var index = 0; index < BitSet256.Capacity; index++)
        {
            Assert.Equal(indices.Contains(index), set.Has(index));
        }
    }

    [Fact]
    public void Clear_RemovesOnlyTheRequestedBit()
    {
        var set = new BitSet256();
        set.Set(10);
        set.Set(200);

        set.Clear(10);

        Assert.False(set.Has(10));
        Assert.True(set.Has(200));
        Assert.Equal(1, set.Count);

        set.Clear(200);

        Assert.True(set.IsEmpty);
    }

    [Fact]
    public void ClearAll_RemovesEveryBit()
    {
        var set = new BitSet256();
        for (var index = 0; index < BitSet256.Capacity; index++)
        {
            set.Set(index);
        }

        set.ClearAll();

        Assert.True(set.IsEmpty);
        Assert.Equal(0, set.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void IndexingOperations_RejectOutOfRangeIndices(int index)
    {
        var set = new BitSet256();

        Assert.Throws<ArgumentOutOfRangeException>(() => set.Set(index));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.Clear(index));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.Has(index));
    }

    [Fact]
    public void UnionWith_AddsEveryBit()
    {
        var left = new BitSet256();
        left.Set(1);
        left.Set(100);

        var right = new BitSet256();
        right.Set(100);
        right.Set(255);

        left.UnionWith(right);

        Assert.Equal([1, 100, 255], Enumerate(left));
    }

    [Fact]
    public void IntersectWith_KeepsOnlySharedBits()
    {
        var left = new BitSet256();
        left.Set(1);
        left.Set(64);
        left.Set(200);

        var right = new BitSet256();
        right.Set(64);
        right.Set(200);
        right.Set(255);

        left.IntersectWith(right);

        Assert.Equal([64, 200], Enumerate(left));
    }

    [Fact]
    public void ExceptWith_RemovesSharedBits()
    {
        var left = new BitSet256();
        left.Set(1);
        left.Set(64);
        left.Set(200);

        var right = new BitSet256();
        right.Set(64);
        right.Set(44);

        left.ExceptWith(right);

        Assert.Equal([1, 200], Enumerate(left));
    }

    [Fact]
    public void SetOperations_DoNotMutateTheOtherSet()
    {
        var left = new BitSet256();
        left.Set(1);
        left.Set(2);

        var right = new BitSet256();
        right.Set(2);
        right.Set(3);

        left.UnionWith(right);

        Assert.Equal([2, 3], Enumerate(right));
    }

    [Fact]
    public void UnionWith_SelfIsIdempotent()
    {
        var set = new BitSet256();
        set.Set(1);
        set.Set(64);
        set.Set(255);

        set.UnionWith(set);

        Assert.Equal([1, 64, 255], Enumerate(set));
        Assert.Equal(3, set.Count);
    }

    [Fact]
    public void ExceptWith_SelfEmptiesTheSet()
    {
        var set = new BitSet256();
        set.Set(0);
        set.Set(128);
        set.Set(255);

        set.ExceptWith(set);

        Assert.True(set.IsEmpty);
        Assert.Equal(0, set.Count);
        Assert.Empty(Enumerate(set));
    }

    [Fact]
    public void IntersectWith_DefaultEmptiesTheSet()
    {
        var set = new BitSet256();
        set.Set(7);
        set.Set(200);

        var empty = default(BitSet256);
        set.IntersectWith(empty);

        Assert.True(set.IsEmpty);
        Assert.Equal(0, set.Count);
        Assert.Empty(Enumerate(set));
    }

    [Fact]
    public void Enumerate_ReturnsSetBitsInAscendingOrder()
    {
        var set = new BitSet256();
        int[] indices = [255, 0, 64, 5, 63, 200, 128, 127];
        foreach (var index in indices)
        {
            set.Set(index);
        }

        Assert.Equal([0, 5, 63, 64, 127, 128, 200, 255], Enumerate(set));
    }

    [Fact]
    public void Enumerate_SupportsForEach()
    {
        var set = new BitSet256();
        set.Set(3);
        set.Set(4);

        var seen = new List<int>();
        foreach (var index in set)
        {
            seen.Add(index);
        }

        Assert.Equal([3, 4], seen);
    }

    [Fact]
    public void Enumerate_SnapshotsTheSet()
    {
        var set = new BitSet256();
        set.Set(1);

        var enumerator = set.Enumerate();
        set.Set(2);

        var seen = new List<int>();
        while (enumerator.MoveNext())
        {
            seen.Add(enumerator.Current);
        }

        Assert.Equal([1], seen);
        Assert.Equal(-1, enumerator.Current);
    }

    [Fact]
    public void EqualsAndHashCode_CompareAllWords()
    {
        var first = new BitSet256();
        first.Set(0);
        first.Set(255);

        var second = new BitSet256();
        second.Set(255);
        second.Set(0);

        Assert.True(first == second);
        Assert.False(first != second);
        Assert.True(first.Equals(second));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        second.Clear(255);

        Assert.True(first != second);
        Assert.NotEqual(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void IsUnmanaged()
    {
        // The generic constraint is the assertion: a managed field would not compile.
        AssertUnmanaged<BitSet256>();
    }

    private static List<int> Enumerate(BitSet256 set)
    {
        var indices = new List<int>();
        var enumerator = set.Enumerate();
        while (enumerator.MoveNext())
        {
            indices.Add(enumerator.Current);
        }

        return indices;
    }

    private static void AssertUnmanaged<T>()
        where T : unmanaged
    {
    }
}
