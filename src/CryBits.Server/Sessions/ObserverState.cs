using CryBits.Core.Ids;

namespace CryBits.Server.Sessions;

/// <summary>
/// The session actor's own facts: the zone it observes and what the client acknowledged.
/// </summary>
/// <remarks>
/// <para>
/// The observer state belongs to the session actor. It is never shared with the simulation, and no
/// transport callback writes it: the actor updates it while processing its own inbox at a tick
/// boundary.
/// </para>
/// <para>
/// This type deliberately does <b>not</b> own the visible chunk set or the wire aliases. Those are
/// tick-thread state owned by <c>ObserverInterest</c>, because only the tick knows the spatial index
/// and the content revision it is simulating. The two meet at exactly one handoff per tick,
/// <c>InterestManager.SyncFrom</c>, which copies the zone and the acknowledgement watermarks one way,
/// from this type into the tick state.
/// </para>
/// <para>
/// A zone change clears the acknowledgement watermarks: the new zone shares no aliases or baselines
/// with the old one, so the next snapshot must be a keyframe.
/// </para>
/// <para>
/// Round-trip and jitter are application-level estimates derived from acknowledgement sequences, not
/// transport counters. A transport may report zero for both; the server does not invent an estimate from
/// a local clock.
/// </para>
/// </remarks>
public sealed class ObserverState
{
    private uint _lastAckedSnapshot;
    private uint _lastAckedInput;

    /// <summary>The zone the session is in, or <see cref="ZoneId.Empty"/> before entry.</summary>
    public ZoneId Zone { get; private set; } = ZoneId.Empty;

    /// <summary>The last snapshot sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedSnapshot => _lastAckedSnapshot;

    /// <summary>The last input sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedInput => _lastAckedInput;

    /// <summary>Returns whether the client acknowledged a snapshot.</summary>
    public bool HasAckedSnapshot => _lastAckedSnapshot != 0;

    /// <summary>The application-level round-trip estimate in milliseconds.</summary>
    public int RoundTripMilliseconds { get; private set; }

    /// <summary>The application-level jitter estimate in milliseconds.</summary>
    public int JitterMilliseconds { get; private set; }

    /// <summary>The last measured application-level inbound bandwidth in bytes per second.</summary>
    public long BytesPerSecond { get; private set; }

    /// <summary>Sets the zone the session observes.</summary>
    /// <param name="zone">The zone identity; must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is empty.</exception>
    /// <remarks>
    /// Entering a different zone clears the acknowledgement watermarks. The aliases and chunks of the
    /// previous zone are owned by the tick state and are released by the zone-change handoff, so the
    /// client must receive a keyframe before the next delta.
    /// </remarks>
    public void EnterZone(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        if (Zone != zone)
        {
            _lastAckedSnapshot = 0;
            _lastAckedInput = 0;
        }

        Zone = zone;
    }

    /// <summary>Records an acknowledged snapshot sequence.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeSnapshot(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedSnapshot)
        {
            return false;
        }

        _lastAckedSnapshot = sequence;
        return true;
    }

    /// <summary>Records an acknowledged input sequence.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeInput(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedInput)
        {
            return false;
        }

        _lastAckedInput = sequence;
        return true;
    }

    /// <summary>Records an application-level round-trip sample.</summary>
    /// <param name="milliseconds">The sample; negative values are ignored.</param>
    public void RecordRoundTrip(int milliseconds)
    {
        if (milliseconds < 0)
        {
            return;
        }

        if (RoundTripMilliseconds > 0)
        {
            JitterMilliseconds = Math.Abs(milliseconds - RoundTripMilliseconds);
        }

        RoundTripMilliseconds = milliseconds;
    }

    /// <summary>Records the measured inbound bandwidth.</summary>
    /// <param name="bytesPerSecond">The sample; negative values are ignored.</param>
    public void RecordBandwidth(long bytesPerSecond)
    {
        if (bytesPerSecond >= 0)
        {
            BytesPerSecond = bytesPerSecond;
        }
    }

    /// <summary>Releases every session fact for the session.</summary>
    /// <remarks>
    /// The tick-side chunks and aliases are not reachable from here; the composition that drains the
    /// session also unregisters the <c>ObserverInterest</c>, which releases them.
    /// </remarks>
    public void Release()
    {
        _lastAckedSnapshot = 0;
        _lastAckedInput = 0;
        RoundTripMilliseconds = 0;
        JitterMilliseconds = 0;
        BytesPerSecond = 0;
        Zone = ZoneId.Empty;
    }
}
