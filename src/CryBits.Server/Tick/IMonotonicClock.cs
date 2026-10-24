using System.Diagnostics;

namespace CryBits.Server.Ticking;

/// <summary>
/// The monotonic time source the tick driver owns.
/// </summary>
/// <remarks>
/// <para>
/// The tick driver is the only component allowed to read a clock. Simulation systems read the tick number
/// from <see cref="CryBits.Core.Time.TickContext"/> and never a timestamp, so authority stays replayable
/// while the driver still has an exact, monotonic deadline.
/// </para>
/// <para>
/// The source is deliberately not <see cref="DateTimeOffset"/> and not the session clock: a wall-clock
/// adjustment must never move the simulation deadline, and the session clock is scoped to lifecycle
/// deadlines. A test supplies <see cref="ManualMonotonicClock"/> and advances it explicitly.
/// </para>
/// </remarks>
public interface IMonotonicClock
{
    /// <summary>The monotonic time, in microseconds, since the clock started.</summary>
    long NowMicroseconds { get; }

    /// <summary>Waits for the supplied duration or until the token is cancelled.</summary>
    /// <param name="duration">How long to wait. Zero or negative completes immediately.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the wait ended.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken);
}

/// <summary>
/// The production monotonic clock, backed by <see cref="Stopwatch"/>.
/// </summary>
/// <remarks>
/// The conversion from stopwatch ticks to microseconds is integer-only and cannot overflow: the whole
/// seconds and the sub-second remainder are scaled separately, so even a multi-year uptime stays inside
/// <see cref="long"/>.
/// </remarks>
public sealed class StopwatchMonotonicClock : IMonotonicClock
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    /// <inheritdoc />
    public long NowMicroseconds
    {
        get
        {
            var ticks = _stopwatch.ElapsedTicks;
            var frequency = Stopwatch.Frequency;
            var seconds = ticks / frequency;
            var remainder = ticks % frequency;

            return (seconds * 1_000_000L) + (remainder * 1_000_000L / frequency);
        }
    }

    /// <inheritdoc />
    public Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken) =>
        duration <= TimeSpan.Zero
            ? Task.CompletedTask
            : Task.Delay(duration, cancellationToken);
}

/// <summary>
/// A deterministic clock a test advances explicitly.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="WaitAsync"/> advances the clock by the requested duration and completes synchronously, so a
/// driver loop runs without real time and the fixed-step behavior of a one-second window is reproducible.
/// </para>
/// <para>
/// <see cref="PendingWait"/> and <see cref="WaitCount"/> let a test observe that the driver asked to wait
/// for the next deadline instead of spinning.
/// </para>
/// </remarks>
public sealed class ManualMonotonicClock : IMonotonicClock
{
    private long _now;

    /// <summary>Creates the clock at a starting time.</summary>
    /// <param name="startMicroseconds">The initial monotonic time in microseconds.</param>
    public ManualMonotonicClock(long startMicroseconds = 1_000_000) => _now = startMicroseconds;

    /// <inheritdoc />
    public long NowMicroseconds => Interlocked.Read(ref _now);

    /// <summary>The last duration a caller waited for, or <see cref="TimeSpan.Zero"/> when none.</summary>
    public TimeSpan PendingWait { get; private set; }

    /// <summary>The number of waits observed.</summary>
    public int WaitCount { get; private set; }

    /// <summary>Advances the clock without waiting.</summary>
    /// <param name="microseconds">The number of microseconds to add.</param>
    public void Advance(long microseconds) => Interlocked.Add(ref _now, microseconds);

    /// <inheritdoc />
    public Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        PendingWait = duration;
        WaitCount++;

        if (duration > TimeSpan.Zero)
        {
            Advance(duration.Ticks / 10);
        }

        return Task.CompletedTask;
    }
}
