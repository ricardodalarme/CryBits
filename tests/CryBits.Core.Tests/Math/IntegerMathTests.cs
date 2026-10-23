using CryBits.Core.Math;

namespace CryBits.Core.Tests.Math;

public sealed class IntegerMathTests
{
    [Theory]
    [InlineData(7, 2, 3)]
    [InlineData(-7, 2, -4)]
    [InlineData(-1, 2, -1)]
    [InlineData(0, 3, 0)]
    [InlineData(8, 2, 4)]
    [InlineData(-8, 2, -4)]
    [InlineData(1023, 1024, 0)]
    [InlineData(-1023, 1024, -1)]
    [InlineData(-1024, 1024, -1)]
    [InlineData(-1025, 1024, -2)]
    [InlineData(int.MinValue, 1, int.MinValue)]
    [InlineData(int.MinValue, 1024, -2_097_152)]
    public void FloorDiv_RoundsTowardNegativeInfinity(int value, int divisor, int expected)
    {
        Assert.Equal(expected, IntegerMath.FloorDiv(value, divisor));
    }

    [Fact]
    public void FloorDiv_HandlesIntMinValueAtTheExactTileBoundary()
    {
        Assert.Equal(int.MinValue, IntegerMath.FloorDiv(int.MinValue, 1));
        Assert.Equal(-2_097_152, IntegerMath.FloorDiv(int.MinValue, 1024));
        Assert.Equal(-2_097_152, IntegerMath.FloorDiv(int.MinValue + 1, 1024));
    }

    [Fact]
    public void FloorDiv_MatchesMathematicalFloor_AcrossSigns()
    {
        for (var divisor = 1; divisor <= 16; divisor++)
        {
            for (var value = -512; value <= 512; value++)
            {
                var expected = (int)System.Math.Floor((double)value / divisor);
                Assert.Equal(expected, IntegerMath.FloorDiv(value, divisor));
            }
        }
    }

    [Theory]
    [InlineData(7, 2, 4)]
    [InlineData(-7, 2, -3)]
    [InlineData(-1, 2, 0)]
    [InlineData(1, 2, 1)]
    [InlineData(0, 3, 0)]
    [InlineData(-8, 2, -4)]
    [InlineData(-1025, 1024, -1)]
    [InlineData(1025, 1024, 2)]
    [InlineData(int.MinValue, 1, int.MinValue)]
    [InlineData(int.MinValue, 1024, -2_097_152)]
    public void CeilDiv_RoundsTowardPositiveInfinity(int value, int divisor, int expected)
    {
        Assert.Equal(expected, IntegerMath.CeilDiv(value, divisor));
    }

    [Fact]
    public void CeilDiv_HandlesIntMinValueAtTheExactTileBoundary()
    {
        Assert.Equal(int.MinValue, IntegerMath.CeilDiv(int.MinValue, 1));
        Assert.Equal(-2_097_152, IntegerMath.CeilDiv(int.MinValue, 1024));
        Assert.Equal(-2_097_151, IntegerMath.CeilDiv(int.MinValue + 1, 1024));
    }

    [Fact]
    public void CeilDiv_MatchesMathematicalCeiling_AcrossSigns()
    {
        for (var divisor = 1; divisor <= 16; divisor++)
        {
            for (var value = -512; value <= 512; value++)
            {
                var expected = (int)System.Math.Ceiling((double)value / divisor);
                Assert.Equal(expected, IntegerMath.CeilDiv(value, divisor));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Divisions_RejectNonPositiveDivisor(int divisor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegerMath.FloorDiv(1, divisor));
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegerMath.CeilDiv(1, divisor));
    }

    [Theory]
    [InlineData(5, 0, 10, 5)]
    [InlineData(-1, 0, 10, 0)]
    [InlineData(11, 0, 10, 10)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(-20, -10, -5, -10)]
    [InlineData(20, -10, -5, -5)]
    public void Clamp_ConstrainsToInclusiveRange(int value, int min, int max, int expected)
    {
        Assert.Equal(expected, IntegerMath.Clamp(value, min, max));
    }

    [Fact]
    public void Clamp_RejectsInvertedRange()
    {
        Assert.Throws<ArgumentException>(() => IntegerMath.Clamp(0, 10, 0));
    }

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(-1, 2, -1)]
    [InlineData(int.MinValue, int.MaxValue, int.MinValue)]
    public void Min_ReturnsSmallerValue(int a, int b, int expected)
    {
        Assert.Equal(expected, IntegerMath.Min(a, b));
    }

    [Theory]
    [InlineData(1, 2, 2)]
    [InlineData(-1, 2, 2)]
    [InlineData(int.MinValue, int.MaxValue, int.MaxValue)]
    public void Max_ReturnsLargerValue(int a, int b, int expected)
    {
        Assert.Equal(expected, IntegerMath.Max(a, b));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(15, 3)]
    [InlineData(16, 4)]
    [InlineData(1024, 32)]
    [InlineData(1_000_000, 1000)]
    [InlineData(long.MaxValue, 3037000499)]
    public void Sqrt_ReturnsFlooredIntegerRoot(long value, long expected)
    {
        Assert.Equal(expected, IntegerMath.Sqrt(value));
    }

    [Fact]
    public void Sqrt_IsExactOnPerfectSquares_AndFloorsJustBelowThem()
    {
        for (var root = 2; root <= 10_000; root++)
        {
            var square = (long)root * root;

            Assert.Equal(root, IntegerMath.Sqrt(square));
            Assert.Equal(root - 1, IntegerMath.Sqrt(square - 1));
            Assert.Equal(root - 1, IntegerMath.Sqrt(square - 2));
        }
    }

    [Theory]
    [InlineData(1_000_000_000_000_000_001L, 1_000_000_000L)] // 1_000_000_000^2 + 1
    [InlineData(1_000_000_002_000_000_000L, 1_000_000_000L)] // 1_000_000_001^2 - 1
    [InlineData(9_223_372_036_854_775_806L, 3_037_000_499L)] // long.MaxValue - 1
    public void Sqrt_FloorsLargeNonSquares(long value, long expected)
    {
        Assert.Equal(expected, IntegerMath.Sqrt(value));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void Sqrt_RejectsNegativeValues(long value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegerMath.Sqrt(value));
    }

    [Theory]
    [InlineData(1000, 3, 2, 1500)]
    [InlineData(7, 1, 2, 3)]
    [InlineData(-7, 1, 2, -3)]
    [InlineData(-1000, 3, 2, -1500)]
    [InlineData(int.MaxValue, 1, 1, int.MaxValue)]
    [InlineData(int.MinValue, 1, 1, int.MinValue)]
    public void MulDiv_UsesWideArithmeticAndTruncatesTowardZero(int value, int multiplier, int divisor, int expected)
    {
        Assert.Equal(expected, IntegerMath.MulDiv(value, multiplier, divisor));
    }

    [Fact]
    public void MulDiv_RejectsZeroDivisor()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegerMath.MulDiv(1, 1, 0));
    }

    [Theory]
    [InlineData(1000, 3, -2, -1500)]
    [InlineData(-1000, 3, -2, 1500)]
    [InlineData(1000, -3, -2, 1500)]
    [InlineData(1, 1, int.MaxValue, 0)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)]
    [InlineData(int.MinValue, -1, 2, 1_073_741_824)]
    public void MulDiv_HandlesNegativeAndExtremeDivisors(int value, int multiplier, int divisor, int expected)
    {
        Assert.Equal(expected, IntegerMath.MulDiv(value, multiplier, divisor));
    }

    [Fact]
    public void MulDiv_ThrowsWhenResultDoesNotFit()
    {
        Assert.Throws<OverflowException>(() => IntegerMath.MulDiv(int.MaxValue, 2, 1));
        Assert.Throws<OverflowException>(() => IntegerMath.MulDiv(int.MaxValue, 3, 2));
        Assert.Throws<OverflowException>(() => IntegerMath.MulDiv(int.MinValue, -1, 1));
        Assert.Throws<OverflowException>(() => IntegerMath.MulDiv(int.MinValue, int.MinValue, 1));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(1024, true)]
    [InlineData(1 << 30, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(-4, false)]
    [InlineData(3, false)]
    [InlineData(6, false)]
    [InlineData(int.MinValue, false)]
    public void IsPowerOfTwo_AcceptsOnlyPositivePowers(int value, bool expected)
    {
        Assert.Equal(expected, IntegerMath.IsPowerOfTwo(value));
    }
}
