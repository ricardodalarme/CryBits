using CryBits.Core.Determinism;

namespace CryBits.Core.Tests.Determinism;

public sealed class RandomStreamTests
{
    [Fact]
    public void StreamIds_HaveTheDeclaredStableValues()
    {
        Assert.Equal(1u, RandomStream.Loot);
        Assert.Equal(2u, RandomStream.Ai);
        Assert.Equal(3u, RandomStream.Spawn);
        Assert.Equal(4u, RandomStream.Combat);
        Assert.Equal(5u, RandomStream.Weather);
        Assert.Equal(6u, RandomStream.Party);
        Assert.Equal(7u, RandomStream.Trade);
        Assert.Equal(8u, RandomStream.Chat);
        Assert.Equal(9u, RandomStream.Content);
    }

    [Fact]
    public void StreamIds_AreUnique()
    {
        uint[] ids =
        [
            RandomStream.Loot,
            RandomStream.Ai,
            RandomStream.Spawn,
            RandomStream.Combat,
            RandomStream.Weather,
            RandomStream.Party,
            RandomStream.Trade,
            RandomStream.Chat,
            RandomStream.Content,
        ];

        Assert.Equal(ids.Length, ids.Distinct().Count());
    }
}
