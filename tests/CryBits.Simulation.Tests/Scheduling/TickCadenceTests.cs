using CryBits.Core.Time;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Verifies the scheduler cadence: every tick, every N ticks, tick zero, and initialization guards.
/// </summary>
public sealed class TickCadenceTests
{
    /// <summary>The every-tick cadence is due on every tick, including tick zero.</summary>
    [Fact]
    public void EveryTick_is_due_on_every_tick()
    {
        var cadence = TickCadence.EveryTick;

        Assert.True(cadence.IsEveryTick);
        Assert.Equal(1, cadence.Interval);

        for (var tick = 0; tick <= 7; tick++)
        {
            Assert.True(cadence.IsDue(new Tick(tick)));
        }
    }

    /// <summary>An every-N cadence runs on the multiples of N, starting at tick zero.</summary>
    /// <param name="interval">The cadence interval.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void EveryN_is_due_on_multiples_of_the_interval(int interval)
    {
        var cadence = TickCadence.EveryN(interval);

        Assert.False(cadence.IsEveryTick);
        Assert.Equal(interval, cadence.Interval);

        for (var tick = 0; tick <= 12; tick++)
        {
            Assert.Equal(tick % interval == 0, cadence.IsDue(new Tick(tick)));
        }
    }

    /// <summary>A non-positive interval cannot describe a schedule.</summary>
    /// <param name="interval">The invalid interval.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void EveryN_rejects_a_non_positive_interval(int interval)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TickCadence.EveryN(interval));
    }

    /// <summary>A default cadence has no interval and cannot answer whether a tick is due.</summary>
    [Fact]
    public void A_default_cadence_is_invalid()
    {
        var cadence = default(TickCadence);

        Assert.Equal(0, cadence.Interval);
        Assert.Throws<InvalidOperationException>(() => cadence.IsDue(Tick.Zero));
    }

    /// <summary>Equal intervals describe equal cadences.</summary>
    [Fact]
    public void Equality_follows_the_interval()
    {
        Assert.Equal(TickCadence.EveryTick, TickCadence.EveryN(1));
        Assert.Equal(TickCadence.EveryN(3), TickCadence.EveryN(3));
        Assert.NotEqual(TickCadence.EveryN(2), TickCadence.EveryN(3));
    }
}
