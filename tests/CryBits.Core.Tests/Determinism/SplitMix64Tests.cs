using CryBits.Core.Determinism;

namespace CryBits.Core.Tests.Determinism;

public sealed class SplitMix64Tests
{
    // Reference SplitMix64 sequence for state 0, from the published reference implementation.
    private static readonly ulong[] SeedZero =
    [
        0xE220A8397B1DCDAF,
        0x6E789E6AA1B965F4,
        0x06C45D188009454F,
        0xF88BB8A8724C81EC,
        0x1B39896A51A8749B,
    ];

    [Fact]
    public void NextUInt64_MatchesReferenceSequenceForSeedZero()
    {
        var mixer = new SplitMix64(0);

        foreach (var expected in SeedZero)
        {
            Assert.Equal(expected, mixer.NextUInt64());
        }
    }

    [Fact]
    public void NextUInt64_MatchesReferenceSequenceForNonZeroSeed()
    {
        var mixer = new SplitMix64(123456789);

        Assert.Equal(0x223C74D93DEB7679UL, mixer.NextUInt64());
        Assert.Equal(0x7A91DD183971EE2EUL, mixer.NextUInt64());
        Assert.Equal(0x310E0831409AFDE5UL, mixer.NextUInt64());
    }

    [Fact]
    public void NextUInt32_ReturnsHighHalfOfNextUInt64()
    {
        var wide = new SplitMix64(777);
        var narrow = new SplitMix64(777);

        for (var i = 0; i < 16; i++)
        {
            Assert.Equal((uint)(wide.NextUInt64() >> 32), narrow.NextUInt32());
        }
    }

    [Fact]
    public void CopiesAdvanceIndependentlyFromTheSamePosition()
    {
        var original = new SplitMix64(42);
        var copy = original;

        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(original.NextUInt64(), copy.NextUInt64());
        }
    }

    [Fact]
    public void DifferentSeedsProduceDifferentSequences()
    {
        var first = new SplitMix64(1);
        var second = new SplitMix64(2);

        Assert.NotEqual(first.NextUInt64(), second.NextUInt64());
    }
}
