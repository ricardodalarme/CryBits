using CryBits.Core.Time;
using CryBits.Server.Ticking;

namespace CryBits.Server.Tests.Ticking;

public sealed class FixedTickSchedulerTests
{
    private static readonly TickRate ThirtyHertz = new(30);

    /// <summary>A rate whose period is an exact number of microseconds, for boundary arithmetic.</summary>
    private static readonly TickRate HundredHertz = new(100);

    [Fact]
    public void FixedStep_RunsExactlyThirtyTicksPerSecond()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, ThirtyHertz, nowMicroseconds: 0);
        var lastBoundary = 0L;

        for (var tick = 0; tick < 30; tick++)
        {
            lastBoundary = scheduler.DeadlineMicroseconds;

            Assert.Equal(1, scheduler.TakeDue(lastBoundary, out var lag));
            Assert.Equal(0, lag);
            Assert.Equal(tick, scheduler.Next.Value);
            scheduler.Take();
        }

        Assert.Equal(1_000_000, lastBoundary);
        Assert.Equal(30, scheduler.Next.Value);
    }

    [Fact]
    public void CatchUp_Zero_WhenNoDeadlinePassed()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);

        var due = scheduler.TakeDue(scheduler.DeadlineMicroseconds - 1, out var lag);

        Assert.Equal(0, due);
        Assert.Equal(0, lag);
        Assert.Equal(0, scheduler.Next.Value);
    }

    [Fact]
    public void CatchUp_One_WhenOnePeriodPassed()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);

        var due = scheduler.TakeDue(scheduler.DeadlineMicroseconds, out var lag);

        Assert.Equal(1, due);
        Assert.Equal(0, lag);
    }

    [Fact]
    public void CatchUp_Two_WhenTwoPeriodsPassed()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);

        var due = scheduler.TakeDue(20_000, out var lag);

        Assert.Equal(2, due);
        Assert.Equal(0, lag);
    }

    [Fact]
    public void CatchUp_Three_IsBoundedToTwoAndReportsOneLagTick()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);

        var due = scheduler.TakeDue(30_000, out var lag);

        Assert.Equal(FixedTickScheduler.DefaultMaxCatchUp, due);
        Assert.Equal(1, lag);
    }

    [Fact]
    public void Lag_RebasesTheDeadlineInsteadOfBursting()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);
        var stalledAt = 110_000;

        var due = scheduler.TakeDue(stalledAt, out var lag);

        Assert.Equal(2, due);
        Assert.Equal(9, lag);
        Assert.Equal(stalledAt + scheduler.PeriodMicroseconds, scheduler.DeadlineMicroseconds);

        // The next wake-up is a normal period away, not immediately overdue again.
        Assert.Equal(0, scheduler.TakeDue(stalledAt, out _));
        Assert.Equal(1, scheduler.TakeDue(scheduler.DeadlineMicroseconds, out _));
    }

    [Fact]
    public void Lag_DoesNotSkipTickNumbers()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0);

        var due = scheduler.TakeDue(50_000, out var lag);
        var executed = new List<long>();

        for (var index = 0; index < due; index++)
        {
            executed.Add(scheduler.Take().Value);
        }

        Assert.True(lag > 0);
        Assert.Equal([0L, 1L], executed);
        Assert.Equal(2, scheduler.Next.Value);
    }

    [Fact]
    public void Deadline_IsAbsolute_AndDoesNotDrift()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, ThirtyHertz, nowMicroseconds: 0);
        var lastBoundary = 0L;

        for (var tick = 0; tick < 90; tick++)
        {
            lastBoundary = scheduler.DeadlineMicroseconds;
            Assert.Equal(1, scheduler.TakeDue(lastBoundary, out _));
            scheduler.Take();
        }

        // Ninety ticks at thirty hertz is exactly three seconds, with no accumulated rounding drift.
        Assert.Equal(3_000_000, lastBoundary);
        Assert.Equal(90, scheduler.Next.Value);
    }

    [Fact]
    public void CatchUp_IsConfigurable()
    {
        var scheduler = new FixedTickScheduler(Tick.Zero, HundredHertz, nowMicroseconds: 0, maxCatchUp: 5);

        var due = scheduler.TakeDue(50_000, out var lag);

        Assert.Equal(5, due);
        Assert.Equal(0, lag);
    }

    [Fact]
    public void UninitializedRate_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FixedTickScheduler(Tick.Zero, default, nowMicroseconds: 0)
        );
    }
}
