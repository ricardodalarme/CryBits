using CryBits.Core.Collections;
using CryBits.Core.Determinism;

namespace CryBits.Core.Tests.Collections;

public sealed class SparseSetTests
{
    [Fact]
    public void Add_StoresValuesById()
    {
        var set = new SparseSet<int>();

        set.Add(3, 30);
        set.Add(0, 0);
        set.Add(7, 70);

        Assert.Equal(3, set.Count);
        Assert.True(set.Contains(0));
        Assert.True(set.Contains(3));
        Assert.True(set.Contains(7));
        Assert.False(set.Contains(1));
        Assert.True(set.TryGet(7, out var value));
        Assert.Equal(70, value);
        Assert.False(set.TryGet(1, out var missing));
        Assert.Equal(0, missing);
    }

    [Fact]
    public void Add_RejectsDuplicates()
    {
        var set = new SparseSet<string>();
        set.Add(5, "first");

        Assert.Throws<InvalidOperationException>(() => set.Add(5, "second"));
        Assert.Equal(1, set.Count);
        Assert.True(set.TryGet(5, out var value));
        Assert.Equal("first", value);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Add_RejectsNegativeIds(int id)
    {
        var set = new SparseSet<int>();

        Assert.Throws<ArgumentOutOfRangeException>(() => set.Add(id, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.Set(id, 1));
    }

    [Fact]
    public void Set_AddsOrUpdates()
    {
        var set = new SparseSet<int>();

        set.Set(4, 40);
        set.Set(4, 44);

        Assert.Equal(1, set.Count);
        Assert.True(set.TryGet(4, out var value));
        Assert.Equal(44, value);
    }

    [Fact]
    public void Remove_SwapsTheLastElementIntoTheRemovedSlot()
    {
        var set = new SparseSet<string>();
        set.Add(1, "a");
        set.Add(2, "b");
        set.Add(3, "c");

        Assert.Equal([1, 2, 3], set.DenseIds.ToArray());
        Assert.True(set.Remove(2));

        Assert.Equal(2, set.Count);
        Assert.Equal([1, 3], set.DenseIds.ToArray());
        Assert.Equal(["a", "c"], set.DenseValues.ToArray());
        Assert.False(set.Contains(2));
        Assert.True(set.TryGet(3, out var moved));
        Assert.Equal("c", moved);
    }

    [Fact]
    public void Remove_ReturnsFalseForAbsentIds()
    {
        var set = new SparseSet<int>();
        set.Add(1, 10);

        Assert.False(set.Remove(0));
        Assert.True(set.Remove(1));
        Assert.False(set.Remove(1));
        Assert.False(set.Remove(-5));
        Assert.Equal(0, set.Count);
    }

    [Fact]
    public void Ids_CanBeReusedAfterRemoval()
    {
        var set = new SparseSet<int>();
        set.Add(9, 90);
        Assert.True(set.Remove(9));

        set.Add(9, 99);

        Assert.Equal(1, set.Count);
        Assert.True(set.TryGet(9, out var value));
        Assert.Equal(99, value);
    }

    [Fact]
    public void DenseSpans_StayParallelAfterMixedMutations()
    {
        var set = new SparseSet<int>();
        for (var id = 0; id < 32; id++)
        {
            set.Add(id, id * 10);
        }

        for (var id = 0; id < 32; id += 3)
        {
            Assert.True(set.Remove(id));
        }

        Assert.Equal(set.Count, set.DenseIds.Length);
        Assert.Equal(set.Count, set.DenseValues.Length);

        for (var dense = 0; dense < set.Count; dense++)
        {
            var id = set.IdAt(dense);
            Assert.Equal(set.GetAt(dense), set.DenseValues[dense]);
            Assert.True(set.TryGet(id, out var value));
            Assert.Equal(value, set.DenseValues[dense]);
        }
    }

    [Fact]
    public void Growth_KeepsEveryValue()
    {
        var set = new SparseSet<int>();
        const int Total = 5000;

        for (var id = 0; id < Total; id++)
        {
            set.Add(id, id * 3);
        }

        Assert.Equal(Total, set.Count);

        for (var id = 0; id < Total; id++)
        {
            Assert.True(set.TryGet(id, out var value));
            Assert.Equal(id * 3, value);
        }
    }

    [Fact]
    public void LargeSparseIds_AreAddressable()
    {
        var set = new SparseSet<int>();

        set.Add(100_000, 7);

        Assert.Equal(1, set.Count);
        Assert.True(set.TryGet(100_000, out var value));
        Assert.Equal(7, value);
        Assert.False(set.Contains(99_999));
        Assert.True(set.Remove(100_000));
        Assert.Equal(0, set.Count);
    }

    [Fact]
    public void Clear_RemovesEverythingAndKeepsTheSetUsable()
    {
        var set = new SparseSet<int>();
        for (var id = 0; id < 64; id++)
        {
            set.Add(id, id);
        }

        set.Clear();

        Assert.Equal(0, set.Count);
        Assert.Empty(set.DenseIds.ToArray());
        Assert.Empty(set.DenseValues.ToArray());
        Assert.False(set.Contains(0));
        Assert.False(set.TryGet(10, out _));

        set.Add(10, 100);

        Assert.Equal(1, set.Count);
        Assert.True(set.TryGet(10, out var value));
        Assert.Equal(100, value);
    }

    [Fact]
    public void InterleavedSmallAndLargeIds_SurviveRemovals()
    {
        var set = new SparseSet<int>();
        int[] ids = [0, 5, 100_000, 7, 250_000, 1, 65_537];
        foreach (var id in ids)
        {
            set.Add(id, id * 2);
        }

        Assert.True(set.Remove(100_000));
        Assert.True(set.Remove(0));
        Assert.True(set.Remove(65_537));

        int[] remaining = [5, 7, 250_000, 1];

        Assert.Equal(remaining.Length, set.Count);
        Assert.False(set.Contains(100_000));
        Assert.False(set.Contains(0));
        Assert.False(set.Contains(65_537));
        Assert.False(set.Remove(100_000));

        foreach (var id in remaining)
        {
            Assert.True(set.TryGet(id, out var value));
            Assert.Equal(id * 2, value);
        }

        Assert.Equal(remaining.Length, set.DenseIds.Length);
        Assert.Equal(remaining.Length, set.DenseValues.Length);

        var denseIds = set.DenseIds.ToArray();
        Assert.Equal(remaining.Length, denseIds.Distinct().Count());
        Assert.All(denseIds, id => Assert.Contains(id, remaining));

        for (var dense = 0; dense < set.Count; dense++)
        {
            Assert.Equal(set.IdAt(dense) * 2, set.GetAt(dense));
        }

        set.Add(100_000, 1);

        Assert.Equal(remaining.Length + 1, set.Count);
        Assert.True(set.TryGet(100_000, out var restored));
        Assert.Equal(1, restored);
    }

    [Fact]
    public void Remove_AfterClear_ReportsAbsentAndKeepsTheSetEmpty()
    {
        var set = new SparseSet<int>();
        for (var id = 0; id < 8; id++)
        {
            set.Add(id, id);
        }

        set.Clear();

        for (var id = 0; id < 8; id++)
        {
            Assert.False(set.Remove(id));
            Assert.False(set.Contains(id));
        }

        Assert.Equal(0, set.Count);
        Assert.Empty(set.DenseIds.ToArray());

        set.Add(3, 33);

        Assert.Equal(1, set.Count);
        Assert.True(set.Remove(3));
        Assert.Equal(0, set.Count);
    }

    [Fact]
    public void GetAtAndIdAt_RejectOutOfRangeDenseIndices()
    {
        var set = new SparseSet<int>();
        set.Add(1, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => set.GetAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.GetAt(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.IdAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.IdAt(1));
    }

    [Fact]
    public void RandomMutations_MatchAReferenceModel()
    {
        var set = new SparseSet<int>();
        var model = new Dictionary<int, int>();
        var random = DeterministicRandom.Create(20260223);

        for (var step = 0; step < 20_000; step++)
        {
            var id = random.NextInt32(500);
            switch (random.NextInt32(3))
            {
                case 0 when !model.ContainsKey(id):
                    set.Add(id, step);
                    model[id] = step;
                    break;
                case 0:
                    Assert.Throws<InvalidOperationException>(() => set.Add(id, step));
                    break;
                case 1:
                    set.Set(id, step);
                    model[id] = step;
                    break;
                default:
                    Assert.Equal(model.Remove(id), set.Remove(id));
                    break;
            }

            Assert.Equal(model.Count, set.Count);
        }

        Assert.Equal(model.Count, set.Count);

        foreach (var (id, value) in model)
        {
            Assert.True(set.TryGet(id, out var stored));
            Assert.Equal(value, stored);
        }

        for (var dense = 0; dense < set.Count; dense++)
        {
            var id = set.IdAt(dense);
            Assert.Equal(model[id], set.GetAt(dense));
        }
    }
}
