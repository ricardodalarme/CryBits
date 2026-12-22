using CryBits.Client.Input;

namespace CryBits.Client.Tests.Input;

public sealed class InputTickClockTests
{
    [Fact]
    public void Sixty_fps_frames_sample_movement_once_per_thirty_hertz_tick()
    {
        var clock = new InputTickClock(ticksPerSecond: 30);
        var ticks = 0;

        for (var frame = 0; frame < 60; frame++)
        {
            if (clock.Advance(1.0 / 60.0))
            {
                ticks++;
            }
        }

        Assert.Equal(30, ticks);
    }

    [Fact]
    public void A_hitch_drops_missed_ticks_instead_of_bursting_them()
    {
        var clock = new InputTickClock(ticksPerSecond: 30);

        Assert.True(clock.Advance(1.0));
        Assert.False(clock.Advance(0.0));
        Assert.False(clock.Advance(1.0 / 60.0));
        Assert.True(clock.Advance(1.0 / 60.0));
    }

    [Fact]
    public void Reset_and_invalid_values_are_handled()
    {
        var clock = new InputTickClock(ticksPerSecond: 30);
        Assert.False(clock.Advance(0.02));
        clock.Reset();
        Assert.False(clock.Advance(0.02));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(-0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputTickClock(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputTickClock(double.NaN));
    }
}
