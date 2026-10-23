using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class WireEntityIdTests
{
    [Fact]
    public void None_IsExplicitAndNotDefault()
    {
        Assert.True(WireEntityId.None.IsNone);
        Assert.False(default(WireEntityId).IsNone);
        Assert.Equal(uint.MaxValue, WireEntityId.None.Value);
        Assert.NotEqual(default, WireEntityId.None);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(42u)]
    [InlineData(uint.MaxValue - 1)]
    public void AnyNonSentinelValue_IsAValidAlias(uint value)
    {
        var id = new WireEntityId(value);

        Assert.False(id.IsNone);
        Assert.NotEqual(WireEntityId.None, id);
        Assert.Equal(value, id.Value);
    }

    [Fact]
    public void CompareTo_OrdersByValue()
    {
        Assert.True(new WireEntityId(1).CompareTo(new WireEntityId(2)) < 0);
        Assert.Equal(0, new WireEntityId(2).CompareTo(new WireEntityId(2)));
    }

    [Fact]
    public void ToString_FormatsSentinelAndValue()
    {
        Assert.Equal("none", WireEntityId.None.ToString());
        Assert.Equal("0", new WireEntityId(0).ToString());
        Assert.Equal("7", new WireEntityId(7).ToString());
    }
}
