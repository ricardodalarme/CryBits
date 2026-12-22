using CryBits.Networking.Udp;

namespace CryBits.Networking.Tests;

public sealed class CloseDrainTests
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualTime _time = new();

    [Fact]
    public void A_close_gives_up_exactly_when_nothing_moved_for_the_idle_time()
    {
        var drain = new CloseDrain(_time, Idle, Limit);
        Assert.False(drain.GivesUp(5));

        _time.Advance(Idle - Tick);
        Assert.False(drain.GivesUp(5));

        _time.Advance(Tick);
        Assert.True(drain.GivesUp(5));
    }

    [Fact]
    public void Progress_restarts_the_idle_time()
    {
        var drain = new CloseDrain(_time, Idle, Limit);
        Assert.False(drain.GivesUp(5));

        for (var outstanding = 4; outstanding > 0; outstanding--)
        {
            _time.Advance(Idle - Tick);
            Assert.False(drain.GivesUp(outstanding));
        }
    }

    [Fact]
    public void A_count_that_only_returns_to_its_lowest_is_not_progress()
    {
        var drain = new CloseDrain(_time, Idle, Limit);
        Assert.False(drain.GivesUp(5));

        _time.Advance(Idle / 2);
        Assert.False(drain.GivesUp(6));

        _time.Advance(Idle / 2);
        Assert.True(drain.GivesUp(5));
    }

    [Fact]
    public void A_trickle_is_cut_off_exactly_at_the_limit()
    {
        var drain = new CloseDrain(_time, Idle, Limit);
        var outstanding = 1000;
        var step = Idle / 2;

        for (var elapsed = step; elapsed < Limit; elapsed += step)
        {
            _time.Advance(step);
            Assert.False(drain.GivesUp(outstanding--));
        }

        _time.Advance(step);
        Assert.True(drain.GivesUp(outstanding));
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
