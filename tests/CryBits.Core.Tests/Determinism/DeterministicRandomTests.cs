using System.Globalization;
using CryBits.Core.Determinism;

namespace CryBits.Core.Tests.Determinism;

// The expected vectors in this file are a permanent replay contract. They pin the exact xoshiro256**
// sequence that recorded replays re-execute. Never regenerate them to make a change pass: if one
// fails, the generator changed and every stored replay must be migrated.
public sealed class DeterministicRandomTests
{
    private static ulong[] Draw(DeterministicRandom random, int count)
    {
        var values = new ulong[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = random.NextUInt64();
        }

        return values;
    }

    private static ulong ReadExpected(string expected)
    {
        expected = expected.StartsWith("0x", StringComparison.Ordinal)
            ? expected[2..]
            : expected;
        return ulong.Parse(expected, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static ulong[] Expected(params string[] values)
    {
        var result = new ulong[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            result[i] = ReadExpected(values[i]);
        }

        return result;
    }

    [Fact]
    public void Create_SeedsStateFromSplitMix64()
    {
        var random = DeterministicRandom.Create(42);

        var state = random.Capture();
        Assert.Equal(0xBDD732262FEB6E95UL, state.S0);
        Assert.Equal(0x28EFE333B266F103UL, state.S1);
        Assert.Equal(0x47526757130F9F52UL, state.S2);
        Assert.Equal(0x581CE1FF0E4AE394UL, state.S3);
        Assert.False(state.IsZero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(42)]
    public void NextUInt64_MatchesPublishedXoshiroVector(int seed)
    {
        var expected = seed switch
        {
            0 => Expected(
                "99ec5f36cb75f2b4",
                "bf6e1f784956452a",
                "1a5f849d4933e6e0",
                "6aa594f1262d2d2c",
                "bba5ad4a1f842e59"),
            1 => Expected(
                "b3f2af6d0fc710c5",
                "853b559647364cea",
                "92f89756082a4514",
                "642e1c7bc266a3a7",
                "b27a48e29a233673"),
            _ => Expected(
                "15780b2e0c2ec716",
                "6104d9866d113a7e",
                "ae17533239e499a1",
                "ecb8ad4703b360a1",
                "fde6dc7fe2ec5e64"),
        };

        var random = DeterministicRandom.Create((ulong)seed);

        Assert.Equal(expected, Draw(random, expected.Length));
    }

    [Fact]
    public void Create_IsReproducibleForTheSameSeed()
    {
        Assert.Equal(Draw(DeterministicRandom.Create(987654321), 32), Draw(DeterministicRandom.Create(987654321), 32));
    }

    [Fact]
    public void Create_DivergesForDifferentSeeds()
    {
        Assert.NotEqual(Draw(DeterministicRandom.Create(1), 16), Draw(DeterministicRandom.Create(2), 16));
    }

    [Fact]
    public void Create_DivergesForSeedsDifferingInOneBit()
    {
        Assert.NotEqual(Draw(DeterministicRandom.Create(0), 8), Draw(DeterministicRandom.Create(1UL << 63), 8));
    }

    [Fact]
    public void NextUInt32_ReturnsHighHalfOfNextUInt64()
    {
        var wide = DeterministicRandom.Create(5150);
        var narrow = DeterministicRandom.Create(5150);

        for (var i = 0; i < 32; i++)
        {
            Assert.Equal((uint)(wide.NextUInt64() >> 32), narrow.NextUInt32());
        }
    }

    [Fact]
    public void CopiesAdvanceIndependentlyFromTheSamePosition()
    {
        var original = DeterministicRandom.Create(11);
        var copy = original;

        Assert.Equal(Draw(original, 16), Draw(copy, 16));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(1000)]
    [InlineData(int.MaxValue)]
    public void NextInt32_StaysInsideBounds(int maxExclusive)
    {
        var random = DeterministicRandom.Create(31337);

        for (var i = 0; i < 10_000; i++)
        {
            var value = random.NextInt32(maxExclusive);
            Assert.InRange(value, 0, maxExclusive - 1);
        }
    }

    [Fact]
    public void NextInt32_CoversTheWholeSmallRange()
    {
        var random = DeterministicRandom.Create(4);
        var seen = new bool[4];

        for (var i = 0; i < 1000; i++)
        {
            seen[random.NextInt32(4)] = true;
        }

        Assert.All(seen, value => Assert.True(value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void NextInt32_RejectsNonPositiveBounds(int maxExclusive)
    {
        var random = DeterministicRandom.Create(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => random.NextInt32(maxExclusive));
    }

    [Theory]
    [InlineData(-100L, -50L)]
    [InlineData(0L, 1L)]
    [InlineData(0L, long.MaxValue)]
    [InlineData(long.MinValue, 0L)]
    [InlineData(long.MinValue, long.MaxValue)]
    public void NextInt64_StaysInsideBounds(long minInclusive, long maxExclusive)
    {
        var random = DeterministicRandom.Create(8);

        for (var i = 0; i < 10_000; i++)
        {
            var value = random.NextInt64(minInclusive, maxExclusive);
            Assert.InRange(value, minInclusive, maxExclusive - 1);
        }
    }

    [Fact]
    public void NextInt64_ProducesMoreThanOneValueAcrossAWideRange()
    {
        var random = DeterministicRandom.Create(5);

        var first = random.NextInt64(long.MinValue, long.MaxValue);
        var second = random.NextInt64(long.MinValue, long.MaxValue);

        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData(5L, 5L)]
    [InlineData(6L, 5L)]
    [InlineData(long.MaxValue, long.MaxValue)]
    [InlineData(long.MaxValue, long.MinValue)]
    public void NextInt64_RejectsEmptyOrInvertedRanges(long minInclusive, long maxExclusive)
    {
        var random = DeterministicRandom.Create(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => random.NextInt64(minInclusive, maxExclusive));
    }

    [Fact]
    public void NextBool_RespectsCertainOutcomes()
    {
        var random = DeterministicRandom.Create(21);

        for (var i = 0; i < 256; i++)
        {
            Assert.False(random.NextBool(0, 5));
            Assert.True(random.NextBool(5, 5));
        }
    }

    [Fact]
    public void NextBool_IsApproximatelyFair()
    {
        var random = DeterministicRandom.Create(22);
        var trueCount = 0;
        const int Draws = 20_000;

        for (var i = 0; i < Draws; i++)
        {
            if (random.NextBool(1, 2))
            {
                trueCount++;
            }
        }

        Assert.InRange(trueCount, (int)(Draws * 0.47), (int)(Draws * 0.53));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    [InlineData(-1, 2)]
    [InlineData(3, 2)]
    public void NextBool_RejectsInvalidProbabilities(int numerator, int denominator)
    {
        var random = DeterministicRandom.Create(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => random.NextBool(numerator, denominator));
    }

    [Fact]
    public void NextBool_ConsumesTheStreamForCertainOutcomes()
    {
        var zero = DeterministicRandom.Create(3);
        var certainty = DeterministicRandom.Create(3);

        _ = zero.NextBool(0, 10);
        _ = certainty.NextBool(10, 10);

        Assert.Equal(zero.NextUInt64(), certainty.NextUInt64());
    }

    [Fact]
    public void Fork_DoesNotAdvanceTheParent()
    {
        var parent = DeterministicRandom.Create(64);
        _ = parent.NextUInt64();
        var before = parent.Capture();

        _ = parent.Fork(RandomStream.Loot);
        _ = parent.Fork(RandomStream.Ai);

        Assert.Equal(before, parent.Capture());
    }

    [Fact]
    public void Fork_ProducesIndependentStreams()
    {
        var parent = DeterministicRandom.Create(65);

        var loot = parent.Fork(RandomStream.Loot);
        var ai = parent.Fork(RandomStream.Ai);

        Assert.NotEqual(Draw(loot, 16), Draw(ai, 16));
        Assert.NotEqual(Draw(parent.Fork(RandomStream.Loot), 16), Draw(parent, 16));
    }

    [Fact]
    public void Fork_IsReproducible()
    {
        var first = DeterministicRandom.Create(66).Fork(RandomStream.Spawn);
        var second = DeterministicRandom.Create(66).Fork(RandomStream.Spawn);

        Assert.Equal(Draw(first, 24), Draw(second, 24));
    }

    [Fact]
    public void Fork_OfAForkDiffersFromTheDirectFork()
    {
        var parent = DeterministicRandom.Create(67);

        var direct = parent.Fork(RandomStream.Combat);
        var nested = parent.Fork(RandomStream.Combat).Fork(RandomStream.Combat);

        Assert.NotEqual(Draw(direct, 8), Draw(nested, 8));
    }

    [Fact]
    public void CaptureAndRestore_ReplaysTheSameValues()
    {
        var random = DeterministicRandom.Create(123);
        for (var i = 0; i < 10; i++)
        {
            _ = random.NextUInt64();
        }

        var saved = random.Capture();
        var expected = Draw(random, 10);

        random.Restore(saved);

        Assert.Equal(saved, random.Capture());
        Assert.Equal(expected, Draw(random, 10));
    }

    [Fact]
    public void Restore_RejectsTheAllZeroState()
    {
        var random = DeterministicRandom.Create(1);

        Assert.Throws<ArgumentException>(() => random.Restore(default));
        Assert.Throws<ArgumentException>(() => random.Restore(new DeterministicRandomState(0, 0, 0, 0)));
    }

    [Fact]
    public void Restore_MatchesThePublishedXoshiro256StarStarVector()
    {
        // s = {1, 2, 3, 4} is the vector printed by the reference xoshiro256** C implementation, so
        // this pins the generator against a foreign implementation rather than against itself.
        var random = DeterministicRandom.Create(1);
        random.Restore(new DeterministicRandomState(1, 2, 3, 4));

        Assert.Equal(
            Expected("2d00", "0", "5a007080", "10e0000000009d80", "10e0b61ce1009d80"),
            Draw(random, 5));
    }

    [Fact]
    public void Restore_AcceptsAStateWithASingleNonZeroWord()
    {
        var random = DeterministicRandom.Create(1);
        random.Restore(new DeterministicRandomState(1, 0, 0, 0));

        Assert.Equal(0UL, random.NextUInt64());
        Assert.Equal(5760UL, random.NextUInt64());
    }

    [Fact]
    public void Create_AcceptsTheMaximumSeed()
    {
        var random = DeterministicRandom.Create(ulong.MaxValue);

        Assert.False(random.Capture().IsZero);

        var draws = Draw(random, 8);
        Assert.Contains(draws, value => value != 0);
        Assert.Equal(draws, Draw(DeterministicRandom.Create(ulong.MaxValue), 8));
    }

    [Fact]
    public void Fork_SameInstanceAndStreamId_ProducesEqualChildren()
    {
        var parent = DeterministicRandom.Create(70);

        var first = parent.Fork(RandomStream.Loot);
        var second = parent.Fork(RandomStream.Loot);

        Assert.Equal(Draw(first, 8), Draw(second, 8));
    }

    [Fact]
    public void Fork_AtDifferentPositions_ProducesDifferentChildren()
    {
        var parent = DeterministicRandom.Create(71);
        var early = parent.Fork(RandomStream.Loot);

        _ = parent.NextUInt64();
        var late = parent.Fork(RandomStream.Loot);

        Assert.NotEqual(Draw(early, 8), Draw(late, 8));
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    public void Fork_AcceptsBoundaryStreamIds(ulong streamId)
    {
        var parent = DeterministicRandom.Create(72);
        var before = parent.Capture();

        var child = parent.Fork(streamId);

        Assert.Equal(before, parent.Capture());
        Assert.False(child.Capture().IsZero);
        Assert.NotEqual(Draw(parent.Fork(streamId), 8), Draw(parent, 8));
    }

    [Fact]
    public void NextInt32_WithARejectionHeavyBound_MatchesAManualRawDrawSimulation()
    {
        // The rejection threshold is ~1.4e9 for this bound, so roughly a third of raw draws are
        // rejected. Comparing result and capture against the manual loop proves the sampler consumes
        // exactly the draws a replay would.
        const int Bound = 1_431_655_766;
        var actual = DeterministicRandom.Create(20261023);
        var expected = DeterministicRandom.Create(20261023);
        var threshold = unchecked((0u - (uint)Bound) % (uint)Bound);

        Assert.NotEqual(0u, threshold);

        for (var i = 0; i < 64; i++)
        {
            uint candidate;
            do
            {
                candidate = expected.NextUInt32();
            }
            while (candidate < threshold);

            Assert.Equal((int)(candidate % (uint)Bound), actual.NextInt32(Bound));
            Assert.Equal(expected.Capture(), actual.Capture());
        }
    }

    [Fact]
    public void NextInt64_WithARejectionHeavyRange_MatchesAManualRawDrawSimulation()
    {
        const long MinInclusive = -(1L << 62);
        const long MaxExclusive = (1L << 62) + 1;
        var range = unchecked((ulong)(MaxExclusive - MinInclusive));
        var minBits = unchecked((ulong)MinInclusive);
        var actual = DeterministicRandom.Create(20261024);
        var expected = DeterministicRandom.Create(20261024);
        var threshold = unchecked((0UL - range) % range);

        Assert.NotEqual(0UL, threshold);

        for (var i = 0; i < 64; i++)
        {
            ulong candidate;
            do
            {
                candidate = expected.NextUInt64();
            }
            while (candidate < threshold);

            var expectedValue = (long)(minBits + (candidate % range));
            var actualValue = actual.NextInt64(MinInclusive, MaxExclusive);

            Assert.Equal(expectedValue, actualValue);
            Assert.InRange(actualValue, MinInclusive, MaxExclusive - 1);
            Assert.Equal(expected.Capture(), actual.Capture());
        }
    }

    [Fact]
    public void NextBool_AtTheMaximumDenominator_IsAlwaysTrueAndConsumesOneRangeRequest()
    {
        var actual = DeterministicRandom.Create(23);
        var expected = DeterministicRandom.Create(23);

        for (var i = 0; i < 64; i++)
        {
            Assert.True(actual.NextBool(int.MaxValue, int.MaxValue));
            _ = expected.NextInt32(int.MaxValue);

            Assert.Equal(expected.Capture(), actual.Capture());
        }
    }

    [Fact]
    public void NextBool_DrawParityWithNextInt32_HoldsForAHighThresholdBound()
    {
        const int Bound = 1_431_655_766;
        var actual = DeterministicRandom.Create(24);
        var expected = DeterministicRandom.Create(24);

        for (var i = 0; i < 64; i++)
        {
            var drawn = expected.NextInt32(Bound);

            Assert.Equal(drawn < Bound - 1, actual.NextBool(Bound - 1, Bound));
            Assert.Equal(expected.Capture(), actual.Capture());
        }
    }

    [Fact]
    public void State_IsPlainDataWithValueEquality()
    {
        var random = DeterministicRandom.Create(9);
        var first = random.Capture();
        var second = random.Capture();

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.False(first.IsZero);
    }
}
