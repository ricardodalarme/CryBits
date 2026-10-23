using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class MapIdTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(MapId.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, MapId.Empty.Value);
        Assert.True(default(MapId).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(MapId.New().Value);
    }

    [Fact]
    public void New_ProducesDistinctIdentities()
    {
        Assert.NotEqual(MapId.New(), MapId.New());
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new MapId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new MapId(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.Equal(0, first.CompareTo(new MapId(first.Value)));
    }
}
