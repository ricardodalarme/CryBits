using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class AssetIdTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(AssetId.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, AssetId.Empty.Value);
        Assert.True(default(AssetId).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(AssetId.New().Value);
    }

    [Fact]
    public void New_ProducesDistinctIdentities()
    {
        Assert.NotEqual(AssetId.New(), AssetId.New());
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.True(second.CompareTo(first) > 0);
        Assert.Equal(0, first.CompareTo(new AssetId(first.Value)));
        Assert.Equal(first, new AssetId(first.Value));
    }
}
