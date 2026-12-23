using CryBits.Core.Time;
using CryBits.Server.Ticking;

namespace CryBits.Server.Tests.Ticking;

/// <summary>The driver pauses at a tick boundary and runs exactly the ticks a development step asks for.</summary>
public sealed class ServerTickDriverControlTests
{
    private static readonly TickRate ThirtyHertz = new(30);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Driver_pauses_and_steps_exactly_the_requested_ticks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new ManualMonotonicClock();
        using var lifetime = new CancellationTokenSource();
        var step = new RecordingTickStep();
        var driver = new ServerTickDriver(step, ThirtyHertz, clock);
        Task running = Task.Run(() => driver.RunAsync(lifetime.Token), ct);
        try
        {
            await driver.PauseAsync(ct).WaitAsync(Timeout, ct);
            Assert.True(driver.IsPaused);

            long pausedAt = driver.LastTick.Value;
            await Task.Delay(50, ct);
            Assert.Equal(pausedAt, driver.LastTick.Value);

            Tick last = await driver.StepAsync(5, ct).WaitAsync(Timeout, ct);
            Assert.Equal(pausedAt + 5, last.Value);
            Assert.Equal(pausedAt + 5, driver.LastTick.Value);
            Assert.Equal(
                [pausedAt + 1, pausedAt + 2, pausedAt + 3, pausedAt + 4, pausedAt + 5],
                step.Ticks.TakeLast(5));

            await Task.Delay(50, ct);
            Assert.Equal(pausedAt + 5, driver.LastTick.Value);

            driver.Resume();
            await WaitUntilAsync(() => driver.LastTick.Value > pausedAt + 5, ct);
        }
        finally
        {
            await lifetime.CancelAsync();
            await running.WaitAsync(Timeout, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Driver_step_requires_positive_ticks()
    {
        var driver = new ServerTickDriver(new RecordingTickStep(), ThirtyHertz, new ManualMonotonicClock());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => driver.StepAsync(0, TestContext.Current.CancellationToken));
        await driver.DisposeAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> done, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!done())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("The driver did not resume within the limit.");
            }

            await Task.Delay(10, cancellationToken);
        }
    }

    private sealed class RecordingTickStep : ITickStep
    {
        private readonly Lock _gate = new();
        private readonly List<long> _ticks = [];

        public IReadOnlyList<long> Ticks
        {
            get
            {
                lock (_gate)
                {
                    return [.. _ticks];
                }
            }
        }

        public TickResult Execute(Tick tick)
        {
            lock (_gate)
            {
                _ticks.Add(tick.Value);
            }

            return new TickResult(tick, 0, 0, 0, 0, false, 0, 0, 0);
        }
    }
}
