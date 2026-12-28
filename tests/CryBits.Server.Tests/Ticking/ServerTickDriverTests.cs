using CryBits.Core.Time;
using CryBits.Server.Metrics;
using CryBits.Server.Ticking;

namespace CryBits.Server.Tests.Ticking;

public sealed class ServerTickDriverTests
{
    private static readonly TickRate ThirtyHertz = new(30);

    /// <summary>A rate with an exact period, so lag arithmetic is pinned without rounding.</summary>
    private static readonly TickRate HundredHertz = new(100);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Driver_RunsExactlyThirtyTicksPerSecond()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();
        var step = new RecordingTickStep
        {
            OnTick = tick =>
            {
                if (tick.Value == 29)
                {
                    lifetime.Cancel();
                }
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock, metrics);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(30, step.Ticks.Count);
        Assert.Equal(Enumerable.Range(0, 30).Select(value => (long)value), step.Ticks);
        Assert.Equal(30, metrics.TickCount);
    }

    [Fact]
    public async Task Driver_RecordsLagAndKeepsTickNumbersContiguous()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();
        const long Period = 10_000;

        var step = new RecordingTickStep
        {
            OnTick = tick =>
            {
                switch (tick.Value)
                {
                    case 0:
                        // Stall the loop for ten periods before the next wake-up.
                        clock.Advance(10 * Period);
                        break;

                    case 2:
                        lifetime.Cancel();
                        break;
                }
            },
        };

        var driver = new ServerTickDriver(step, HundredHertz, clock, metrics);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        // Two ticks were due; the rest of the stall was reported as lag instead of replaying it.
        Assert.Equal([0L, 1L, 2L], step.Ticks);
        Assert.Equal(8, metrics.LagTickCount);
        Assert.True(metrics.MissedDeadlineCount >= 1);
    }

    [Fact]
    public async Task Driver_BoundsCatchUp()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();
        const long Period = 10_000;

        var step = new RecordingTickStep
        {
            OnTick = tick =>
            {
                if (tick.Value == 0)
                {
                    clock.Advance(20 * Period);
                }

                if (tick.Value == 2)
                {
                    lifetime.Cancel();
                }
            },
        };

        var driver = new ServerTickDriver(step, HundredHertz, clock, metrics, maxCatchUp: 2);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal([0L, 1L, 2L], step.Ticks);
        Assert.Equal(18, metrics.LagTickCount);
    }

    [Fact]
    public async Task Driver_CountsLagAtThirtyHertz()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();
        const long PeriodMicroseconds = 1_000_000 / 30;

        var step = new RecordingTickStep
        {
            OnTick = tick =>
            {
                if (tick.Value == 0)
                {
                    // Ten periods of stall at the production rate, whose period is not an exact number of
                    // microseconds: the scheduler accumulates the remainder instead of drifting.
                    clock.Advance(10 * PeriodMicroseconds);
                }

                if (tick.Value == 2)
                {
                    lifetime.Cancel();
                }
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock, metrics);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal([0L, 1L, 2L], step.Ticks);

        // The 30 Hz period is 33 333.33 microseconds, so a stall measured in whole periods lands within a
        // tick of the nominal count; the scheduler's exact remainder accumulation is pinned separately.
        Assert.InRange(metrics.LagTickCount, 7, 8);
        Assert.Equal(3, metrics.TickCount);
        Assert.Equal(1, metrics.MissedDeadlineCount);
    }

    [Fact]
    public async Task Driver_LatchesTheFaultCountForHealth()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        var step = new RecordingTickStep
        {
            Handler = tick =>
            {
                if (tick.Value == 1)
                {
                    lifetime.Cancel();
                }

                return new TickResult(tick, 0, 0, 0, 1, 0, 0, 0);
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.True(driver.HasFaulted);
        Assert.Equal(2, driver.FaultedTickCount);
        Assert.Equal(1, driver.LastTick.Value);
    }

    [Fact]
    public async Task Driver_ThrowingTickIsUnhealthyAndKeepsRunning()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();

        var step = new RecordingTickStep
        {
            Handler = tick =>
            {
                if (tick.Value == 2)
                {
                    lifetime.Cancel();
                }

                throw new InvalidOperationException("The pipeline failed on purpose.");
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock, metrics);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.True(driver.HasFaulted);
        Assert.Equal(3, step.Ticks.Count);
        Assert.Equal(3, metrics.FaultedTickCount);
        Assert.Equal(3, metrics.TickCount);
    }

    [Fact]
    public async Task Driver_RecordsFaultedResult()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        using var metrics = new TickMetrics();

        var step = new RecordingTickStep
        {
            Handler = tick =>
            {
                if (tick.Value == 1)
                {
                    lifetime.Cancel();
                }

                return new TickResult(tick, 0, 0, 0, 1, 0, 0, 0);
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock, metrics);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.True(driver.HasFaulted);
        Assert.Equal(2, metrics.FaultedTickCount);
    }

    [Fact]
    public async Task Driver_ReportsTheLastTick()
    {
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        var step = new RecordingTickStep
        {
            OnTick = tick =>
            {
                if (tick.Value == 4)
                {
                    lifetime.Cancel();
                }
            },
        };

        var driver = new ServerTickDriver(step, ThirtyHertz, clock);
        await Task.Run(() => driver.RunAsync(lifetime.Token), TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(4, driver.LastTick.Value);
    }

    private sealed class RecordingTickStep : ITickStep
    {
        public List<long> Ticks { get; } = [];

        public Action<Tick>? OnTick { get; init; }

        public Func<Tick, TickResult>? Handler { get; init; }

        public TickResult Execute(Tick tick)
        {
            Ticks.Add(tick.Value);
            OnTick?.Invoke(tick);

            return Handler is not null ? Handler(tick) : new TickResult(tick, 0, 0, 0, 0, 0, 0, 0);
        }
    }
}
