using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class ZoneIdTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(ZoneId.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, ZoneId.Empty.Value);
        Assert.True(default(ZoneId).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(ZoneId.New().Value);
    }

    [Fact]
    public void New_ProducesDistinctIdentities()
    {
        Assert.NotEqual(ZoneId.New(), ZoneId.New());
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new ZoneId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new ZoneId(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.Equal(0, first.CompareTo(new ZoneId(first.Value)));
    }
}
