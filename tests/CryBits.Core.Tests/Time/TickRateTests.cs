using CryBits.Core.Time;
using System.Globalization;

namespace CryBits.Core.Tests.Time;

public sealed class TickRateTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(100)]
    [InlineData(1000)]
    public void Construct_AcceptsSupportedRates(int hertz)
    {
        var rate = new TickRate(hertz);

        Assert.Equal(hertz, rate.Hertz);
        Assert.Equal(hertz, rate.TicksPerSecond);
        Assert.Equal($"{hertz}Hz", rate.ToString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Construct_RejectsRatesOutsideTheSupportedRange(int hertz)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TickRate(hertz));
    }

    [Fact]
    public void TickDuration_UsesWholeTimeSpanTicks()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), new TickRate(1).TickDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(1), new TickRate(1000).TickDuration);
        Assert.Equal(TimeSpan.FromTicks(166_666), new TickRate(60).TickDuration);
        Assert.Equal(TimeSpan.FromTicks(3_333_333), new TickRate(3).TickDuration);
        Assert.Equal(TimeSpan.FromTicks(1_428_571), new TickRate(7).TickDuration);
    }

    [Fact]
    public void DefaultInstance_IsInvalid()
    {
        Assert.Equal(0, default(TickRate).Hertz);
        Assert.Throws<InvalidOperationException>(() => default(TickRate).TickDuration);
        Assert.Throws<InvalidOperationException>(() => default(TickRate).TicksFor(TimeSpan.Zero));
    }

    [Fact]
    public void Add_AdvancesTheTick()
    {
        var rate = new TickRate(60);

        Assert.Equal(new Tick(15), rate.Add(new Tick(10), 5));
        Assert.Equal(new Tick(7), rate.Add(new Tick(10), -3));
        Assert.Equal(new Tick(10), rate.Add(new Tick(10), 0));
    }

    [Fact]
    public void Add_RejectsOverflow()
    {
        var rate = new TickRate(60);

        Assert.Throws<OverflowException>(() => rate.Add(new Tick(long.MaxValue), 1));
        Assert.Throws<OverflowException>(() => rate.Add(new Tick(long.MinValue), -1));
    }

    [Theory]
    [InlineData(20, 0, 0, 0)]
    [InlineData(20, 1, 0, 20)]
    [InlineData(20, 0, 500, 10)]
    [InlineData(20, 1, 500, 30)]
    [InlineData(60, 0, 100, 6)]
    [InlineData(3, 0, 500, 1)]
    [InlineData(1000, 0, 1, 1)]
    [InlineData(60, 0, 16, 0)]
    public void TicksFor_RoundsDownAndUsesIntegerMath(int hertz, int seconds, int milliseconds, long expected)
    {
        var duration = TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(milliseconds);

        Assert.Equal(expected, new TickRate(hertz).TicksFor(duration));
    }

    [Fact]
    public void TicksFor_RejectsNegativeDurations()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TickRate(60).TicksFor(TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void TicksFor_HandlesLargeDurationsWithoutOverflow()
    {
        var duration = TimeSpan.FromDays(365 * 100);

        Assert.Equal(365L * 100 * 24 * 60 * 60 * 60, new TickRate(60).TicksFor(duration));
    }

    [Theory]
    [InlineData(1, 922_337_203_685L)]
    [InlineData(7, 6_456_360_425_798L)]
    [InlineData(1000, 922_337_203_685_477L)]
    public void TicksFor_HandlesTheMaximumDuration(int hertz, long expected)
    {
        Assert.Equal(expected, new TickRate(hertz).TicksFor(TimeSpan.MaxValue));
    }

    [Fact]
    public void TicksFor_TruncatesDurationsShorterThanOneTick()
    {
        Assert.Equal(0, new TickRate(60).TicksFor(TimeSpan.FromTicks(1)));
        Assert.Equal(0, new TickRate(1).TicksFor(TimeSpan.FromMilliseconds(999)));
        Assert.Equal(0, new TickRate(1000).TicksFor(TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 1000 - 1)));
        Assert.Equal(1, new TickRate(1000).TicksFor(TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 1000)));
    }

    [Fact]
    public void Equality_ComparesTheRate()
    {
        Assert.Equal(new TickRate(60), new TickRate(60));
        Assert.NotEqual(new TickRate(60), new TickRate(30));
    }

    [Fact]
    public void ToString_UsesInvariantCultureEvenWhenTheCurrentCultureDiffers()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = culture;

            Assert.Equal("60Hz", new TickRate(60).ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
