using System.Diagnostics.Metrics;
using CryBits.Server.Operations;

namespace CryBits.Server.Ticking;

/// <summary>
/// The tick driver's metrics.
/// </summary>
/// <remarks>
/// <para>
/// The recorder joins the existing <c>CryBits.Server</c> meter, so an operator subscribing to
/// <see cref="ServerMetrics.MeterName"/> sees tick telemetry next to session and persistence telemetry
/// without a second exporter configuration.
/// </para>
/// <para>
/// Every instrument also has a plain counter on this type. A host exposes the instruments through its
/// scrape endpoint, while a test asserts the counter without a meter listener.
/// </para>
/// </remarks>
public sealed class TickMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _ticks;
    private readonly Counter<long> _lagTicks;
    private readonly Counter<long> _faultedTicks;
    private readonly Counter<long> _missedDeadlines;
    private readonly Histogram<long> _durationMicroseconds;
    private long _tickCount;
    private long _lagTickCount;
    private long _faultedTickCount;
    private long _missedDeadlineCount;
    private int _disposed;

    /// <summary>Creates the recorder.</summary>
    public TickMetrics()
    {
        _meter = new Meter(ServerMetrics.MeterName);
        _ticks = _meter.CreateCounter<long>("crybits.server.tick.count");
        _lagTicks = _meter.CreateCounter<long>("crybits.server.tick.lag");
        _faultedTicks = _meter.CreateCounter<long>("crybits.server.tick.faulted");
        _missedDeadlines = _meter.CreateCounter<long>("crybits.server.tick.deadline_missed");
        _durationMicroseconds = _meter.CreateHistogram<long>(
            "crybits.server.tick.duration",
            unit: "us",
            description: "Wall time one authoritative tick took, measured by the monotonic clock."
        );
    }

    /// <summary>The number of ticks executed since startup.</summary>
    public long TickCount => Interlocked.Read(ref _tickCount);

    /// <summary>The number of ticks abandoned as lag since startup.</summary>
    public long LagTickCount => Interlocked.Read(ref _lagTickCount);

    /// <summary>The number of ticks that faulted since startup.</summary>
    public long FaultedTickCount => Interlocked.Read(ref _faultedTickCount);

    /// <summary>The number of wake-ups that found work for more than one tick.</summary>
    public long MissedDeadlineCount => Interlocked.Read(ref _missedDeadlineCount);

    /// <summary>Records one executed tick.</summary>
    /// <param name="durationMicroseconds">How long the tick took, in microseconds.</param>
    /// <param name="faulted">Whether the tick surfaced a fault.</param>
    public void Tick(long durationMicroseconds, bool faulted)
    {
        Interlocked.Increment(ref _tickCount);
        _ticks.Add(1);
        _durationMicroseconds.Record(durationMicroseconds);

        if (faulted)
        {
            Fault();
        }
    }

    /// <summary>Records a faulted tick.</summary>
    public void Fault()
    {
        Interlocked.Increment(ref _faultedTickCount);
        _faultedTicks.Add(1);
    }

    /// <summary>Records lag: ticks that were due but abandoned to keep the loop live.</summary>
    /// <param name="lagTicks">The number of abandoned ticks; non-positive values are ignored.</param>
    public void Lag(int lagTicks)
    {
        if (lagTicks <= 0)
        {
            return;
        }

        Interlocked.Add(ref _lagTickCount, lagTicks);
        _lagTicks.Add(lagTicks);
    }

    /// <summary>Records that one wake-up had more than one tick due.</summary>
    /// <param name="dueTicks">The number of ticks that were due.</param>
    public void CaughtUp(int dueTicks)
    {
        if (dueTicks > 1)
        {
            Interlocked.Increment(ref _missedDeadlineCount);
            _missedDeadlines.Add(1);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
