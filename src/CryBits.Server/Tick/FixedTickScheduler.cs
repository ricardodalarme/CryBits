using CryBits.Core.Time;

// The folder is Tick/, but the namespace is Ticking so the namespace itself does not shadow the
// CryBits.Core.Time.Tick type it schedules.
namespace CryBits.Server.Ticking;

/// <summary>
/// The fixed-step deadline arithmetic of the authoritative tick loop.
/// </summary>
/// <remarks>
/// <para>
/// The scheduler keeps an absolute deadline and advances it by the exact period of the configured rate.
/// It never integrates a measured duration and never uses <see cref="TickRate.TickDuration"/> as a step:
/// truncating 30 Hz to thirty-three milliseconds would drift a full second per minute.
/// </para>
/// <para>
/// The period is <c>1 / hertz</c> seconds, which is not an integral number of microseconds for most
/// rates. It is accumulated as an exact rational value: a whole number of microseconds plus a remainder
/// counter over <c>hertz</c>. Three consecutive 30 Hz periods therefore take 33 333, 33 333, and 33 334
/// microseconds, and exactly thirty ticks fit in one second.
/// </para>
/// <para>
/// Catch-up is bounded by <see cref="MaxCatchUp"/>: a host that stalled for a hundred ticks must not
/// replay a hundred ticks before admitting input. The ticks beyond the bound are reported as
/// the lag count and the deadline is rebased to the current time, so the loop keeps a live
/// horizon instead of alternating between a freeze and a burst. Lag is never silent: the driver records
/// it as a metric and a structured log entry.
/// </para>
/// </remarks>
public sealed class FixedTickScheduler
{
    /// <summary>The default number of ticks one wake-up may catch up.</summary>
    public const int DefaultMaxCatchUp = 2;

    private readonly int _hertz;
    private readonly long _periodWholeMicroseconds;
    private readonly int _periodRemainderMicroseconds;
    private long _deadlineMicroseconds;
    private int _remainder;
    private Tick _next;

    /// <summary>Creates a scheduler that starts its first tick at the supplied time.</summary>
    /// <param name="next">The first tick to run.</param>
    /// <param name="rate">The fixed simulation frequency.</param>
    /// <param name="nowMicroseconds">The monotonic time the schedule starts at.</param>
    /// <param name="maxCatchUp">The number of ticks one wake-up may run; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxCatchUp"/> is not positive, or <paramref name="rate"/> is not initialized.
    /// </exception>
    public FixedTickScheduler(
        Tick next,
        TickRate rate,
        long nowMicroseconds,
        int maxCatchUp = DefaultMaxCatchUp)
    {
        if (rate.Hertz < TickRate.MinHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rate),
                rate,
                "The tick rate is not initialized; construct it with a positive hertz value.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCatchUp);

        _hertz = rate.Hertz;
        _periodWholeMicroseconds = 1_000_000L / _hertz;
        _periodRemainderMicroseconds = (int)(1_000_000L % _hertz);
        _deadlineMicroseconds = nowMicroseconds + _periodWholeMicroseconds;
        _remainder = _periodRemainderMicroseconds;
        _next = next;
        MaxCatchUp = maxCatchUp;
    }

    /// <summary>The number of ticks one wake-up may run.</summary>
    public int MaxCatchUp { get; }

    /// <summary>The next tick the driver will run.</summary>
    public Tick Next => _next;

    /// <summary>The absolute monotonic deadline of the next tick, in microseconds.</summary>
    public long DeadlineMicroseconds => _deadlineMicroseconds;

    /// <summary>The nominal period of one tick, truncated to whole microseconds.</summary>
    public long PeriodMicroseconds => _periodWholeMicroseconds;

    /// <summary>
    /// Takes the number of ticks that are due at <paramref name="nowMicroseconds"/>.
    /// </summary>
    /// <param name="nowMicroseconds">The current monotonic time.</param>
    /// <param name="lagTicks">
    /// The number of due ticks abandoned because the catch-up bound was reached, or zero when the schedule
    /// kept up.
    /// </param>
    /// <returns>The number of ticks the driver must run, from zero to <see cref="MaxCatchUp"/>.</returns>
    /// <remarks>
    /// A non-zero <paramref name="lagTicks"/> rebases the deadline to one full period after
    /// <paramref name="nowMicroseconds"/>, so the next wake-up is a normal period away instead of
    /// immediately overdue again.
    /// </remarks>
    public int TakeDue(long nowMicroseconds, out int lagTicks)
    {
        var due = 0;

        while (nowMicroseconds >= _deadlineMicroseconds && due < MaxCatchUp)
        {
            due++;
            AdvanceDeadline();
        }

        if (due == MaxCatchUp && nowMicroseconds >= _deadlineMicroseconds)
        {
            // The catch-up bound is reached with at least one full period still overdue. Count every
            // whole period that elapsed and rebase the horizon so the loop stops chasing the stall.
            lagTicks = 1 + (int)Math.Min(
                (nowMicroseconds - _deadlineMicroseconds) / _periodWholeMicroseconds,
                int.MaxValue - 1);

            Rebase(nowMicroseconds);
            return due;
        }

        lagTicks = 0;
        return due;
    }

    /// <summary>Takes the next tick and advances the internal tick counter.</summary>
    /// <returns>The tick the caller must run now.</returns>
    public Tick Take()
    {
        var tick = _next;
        _next = _next.Next;
        return tick;
    }

    /// <summary>Moves the deadline to one full period after the supplied time.</summary>
    /// <param name="nowMicroseconds">The monotonic time to rebase to.</param>
    /// <remarks>
    /// Used after a development pause or step so resuming starts a fresh cadence instead of treating
    /// the paused time as simulation lag and catching up.
    /// </remarks>
    public void Rebase(long nowMicroseconds)
    {
        _deadlineMicroseconds = nowMicroseconds + _periodWholeMicroseconds;
        _remainder = _periodRemainderMicroseconds;
    }

    /// <summary>Moves the deadline one exact period forward.</summary>
    private void AdvanceDeadline()
    {
        _remainder += _periodRemainderMicroseconds;

        if (_remainder >= _hertz)
        {
            _remainder -= _hertz;
            _deadlineMicroseconds += _periodWholeMicroseconds + 1;
            return;
        }

        _deadlineMicroseconds += _periodWholeMicroseconds;
    }

}
