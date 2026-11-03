using CryBits.Core.Time;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

/// <summary>
/// The health of the authoritative tick loop as the host sees it.
/// </summary>
/// <remarks>
/// <para>
/// The driver is the only owner of this state, so the host reads it through this narrow seam instead of
/// scraping a meter. <see cref="FaultedTickCount"/> is what the runtime reports and what the health policy
/// degrades on (ADR-055): a faulted tick does not make the server "not running".
/// </para>
/// <para>
/// <see cref="HasFaulted"/> is <b>diagnostic only</b>. It latches at the first fault and never clears, so it
/// must not be folded into a running or accepting flag; a host that has recovered from one bad tick is still
/// running. Use <see cref="FaultedTickCount"/> to decide whether anything faulted at all.
/// </para>
/// </remarks>
public interface ITickHealth
{
    /// <summary>Returns whether a tick ever faulted since the driver started.</summary>
    /// <remarks>
    /// Diagnostic only: the latch never clears, so it says "something faulted once", not "the loop is down".
    /// Health evaluation must use <see cref="FaultedTickCount"/> instead.
    /// </remarks>
    bool HasFaulted { get; }

    /// <summary>The number of ticks that faulted since the driver started.</summary>
    long FaultedTickCount { get; }

    /// <summary>The last tick that completed, or the tick before the start when none ran.</summary>
    CryBits.Core.Time.Tick LastTick { get; }
}

/// <summary>
/// Drives the authoritative tick at a fixed rate on a monotonic deadline.
/// </summary>
/// <remarks>
/// <para>
/// The driver owns time and cadence only: it decides when a tick is due, how many ticks one wake-up may
/// catch up, and what lag to report. The tick sequence itself belongs to <see cref="ITickStep"/>.
/// </para>
/// <para>
/// The deadline is absolute and derived from the monotonic clock, never from an accumulated measured
/// duration. A slow tick therefore shifts the next deadline instead of permanently shrinking the step.
/// Catch-up is bounded by <see cref="FixedTickScheduler.MaxCatchUp"/>; everything beyond the bound is
/// counted as lag and logged once per wake-up, so a stall is visible instead of quietly reducing the
/// simulation rate.
/// </para>
/// <para>
/// An exception escaping a tick is an invariant failure of the pipeline, not a client error. It is recorded,
/// logged, and surfaced as a degraded tick, and the loop continues: a single broken tick must not stop the
/// server's clock while other sessions still need their state saved. The latch is diagnostic only — the
/// running flag belongs to the listener and the session loops (ADR-055).
/// </para>
/// </remarks>
public sealed class ServerTickDriver : ITickHealth, IAsyncDisposable
{
    private readonly ITickStep _step;
    private readonly IMonotonicClock _clock;
    private readonly FixedTickScheduler _scheduler;
    private readonly TickMetrics? _metrics;
    private readonly ILogger<ServerTickDriver> _logger;
    private int _faulted;
    private long _faultedTicks;
    private long _lastTick;

    /// <summary>Creates the driver.</summary>
    /// <param name="step">The authoritative tick sequence.</param>
    /// <param name="rate">The fixed simulation frequency.</param>
    /// <param name="clock">The monotonic clock; a test supplies a manual one.</param>
    /// <param name="metrics">The tick metrics, or <see langword="null"/> when none is configured.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="startTick">The first tick to run, or <see langword="null"/> for <see cref="Tick.Zero"/>.</param>
    /// <param name="maxCatchUp">
    /// The number of ticks one wake-up may run, or <see langword="null"/> for
    /// <see cref="FixedTickScheduler.DefaultMaxCatchUp"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The rate is not initialized, or the catch-up bound is not positive.
    /// </exception>
    public ServerTickDriver(
        ITickStep step,
        TickRate rate,
        IMonotonicClock clock,
        TickMetrics? metrics = null,
        ILogger<ServerTickDriver>? logger = null,
        Tick? startTick = null,
        int? maxCatchUp = null)
    {
        _step = step ?? throw new ArgumentNullException(nameof(step));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _metrics = metrics;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerTickDriver>.Instance;
        _scheduler = new FixedTickScheduler(
            startTick ?? Tick.Zero,
            rate,
            clock.NowMicroseconds,
            maxCatchUp ?? FixedTickScheduler.DefaultMaxCatchUp);
        _lastTick = (startTick ?? Tick.Zero).Value - 1;
    }

    /// <summary>The scheduler the driver runs on.</summary>
    public FixedTickScheduler Scheduler => _scheduler;

    /// <summary>The last tick that ran, or the tick before the start when none ran yet.</summary>
    public Tick LastTick => new(Volatile.Read(ref _lastTick));

    /// <inheritdoc />
    public bool HasFaulted => Volatile.Read(ref _faulted) != 0;

    /// <inheritdoc />
    public long FaultedTickCount => Interlocked.Read(ref _faultedTicks);

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var now = _clock.NowMicroseconds;
            var due = _scheduler.TakeDue(now, out var lagTicks);

            if (lagTicks > 0)
            {
                _metrics?.Lag(lagTicks);
                _logger.LogWarning(
                    "SimulationLag: {LagTicks} tick(s) were abandoned at tick {Tick} because the loop was more than {MaxCatchUp} tick(s) behind. The horizon was rebased and the loop keeps running.",
                    lagTicks,
                    _scheduler.Next.Value,
                    _scheduler.MaxCatchUp);
            }

            _metrics?.CaughtUp(due);

            if (due == 0)
            {
                var waitMicroseconds = _scheduler.DeadlineMicroseconds - now;

                if (waitMicroseconds > 0)
                {
                    var wait = TimeSpan.FromMicroseconds(waitMicroseconds);

                    try
                    {
                        await _clock.WaitAsync(wait, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }

                continue;
            }

            for (var index = 0; index < due; index++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                ExecuteOne();
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Runs exactly one tick and records its metrics.</summary>
    private void ExecuteOne()
    {
        var tick = _scheduler.Take();
        var started = _clock.NowMicroseconds;
        var faulted = false;

        try
        {
            var result = _step.Execute(tick);
            faulted = result.IsFaulted;
        }
        catch (OutOfMemoryException)
        {
            throw;
        }
        catch (Exception exception)
        {
            faulted = true;
            _logger.LogError(
                exception,
                "The tick pipeline threw at tick {Tick}; the driver keeps the fixed cadence and reports the server unhealthy.",
                tick.Value);
        }

        if (faulted)
        {
            // Latch both the flag and the count: a zone that faults on every tick must read unhealthy,
            // and the host must be able to report how often it happened.
            Volatile.Write(ref _faulted, 1);
            Interlocked.Increment(ref _faultedTicks);
        }

        Volatile.Write(ref _lastTick, tick.Value);
        _metrics?.Tick(_clock.NowMicroseconds - started, faulted);
    }
}
