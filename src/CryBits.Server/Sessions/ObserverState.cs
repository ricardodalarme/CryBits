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
/// <b>Zone handoff.</b> A warp changes the observed zone from the tick thread while the session actor
/// may be processing an acknowledgement. Every read and write of the zone and the watermarks therefore
/// takes one lock, and an acknowledgement names the zone it belongs to: the zone check and the watermark
/// update are one atomic step, so a delayed acknowledgement from the zone the session left can never
/// become the baseline of the zone it entered. <see cref="ZoneGeneration"/> advances on every zone
/// change so a caller can tell two visits to the same zone apart.
/// </para>
/// <para>
/// Round-trip and jitter are application-level estimates derived from acknowledgement sequences, not
/// transport counters. A transport may report zero for both; the server does not invent an estimate from
/// a local clock.
/// </para>
/// </remarks>
public sealed class ObserverState
{
    private readonly Lock _sync = new();
    private uint _lastAckedSnapshot;
    private uint _lastAckedInput;
    private ZoneId _zone = ZoneId.Empty;
    private uint _zoneGeneration;
    private int _roundTripMilliseconds;
    private int _jitterMilliseconds;
    private long _bytesPerSecond;

    /// <summary>The zone the session is in, or <see cref="ZoneId.Empty"/> before entry.</summary>
    public ZoneId Zone
    {
        get
        {
            lock (_sync)
            {
                return _zone;
            }
        }
    }

    /// <summary>
    /// How many times the observed zone has changed.
    /// </summary>
    /// <remarks>
    /// The value advances when <see cref="EnterZone"/> moves the session to a different zone. A caller that
    /// remembers the generation it handed a snapshot out under can tell a visit to a zone apart from a later
    /// visit to the same zone.
    /// </remarks>
    public uint ZoneGeneration
    {
        get
        {
            lock (_sync)
            {
                return _zoneGeneration;
            }
        }
    }

    /// <summary>The last snapshot sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedSnapshot
    {
        get
        {
            lock (_sync)
            {
                return _lastAckedSnapshot;
            }
        }
    }

    /// <summary>The last input sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedInput
    {
        get
        {
            lock (_sync)
            {
                return _lastAckedInput;
            }
        }
    }

    /// <summary>Returns whether the client acknowledged a snapshot.</summary>
    public bool HasAckedSnapshot
    {
        get
        {
            lock (_sync)
            {
                return _lastAckedSnapshot != 0;
            }
        }
    }

    /// <summary>The application-level round-trip estimate in milliseconds.</summary>
    public int RoundTripMilliseconds
    {
        get
        {
            lock (_sync)
            {
                return _roundTripMilliseconds;
            }
        }
    }

    /// <summary>The application-level jitter estimate in milliseconds.</summary>
    public int JitterMilliseconds
    {
        get
        {
            lock (_sync)
            {
                return _jitterMilliseconds;
            }
        }
    }

    /// <summary>The last measured application-level inbound bandwidth in bytes per second.</summary>
    public long BytesPerSecond
    {
        get
        {
            lock (_sync)
            {
                return _bytesPerSecond;
            }
        }
    }

    /// <summary>Sets the zone the session observes.</summary>
    /// <param name="zone">The zone identity; must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is empty.</exception>
    /// <remarks>
    /// Entering a different zone clears the acknowledgement watermarks and advances
    /// <see cref="ZoneGeneration"/>. The aliases and chunks of the previous zone are owned by the tick state
    /// and are released by the zone-change handoff, so the client must receive a keyframe before the next
    /// delta. The update is atomic with respect to acknowledgement processing.
    /// </remarks>
    public void EnterZone(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        lock (_sync)
        {
            if (_zone != zone)
            {
                _lastAckedSnapshot = 0;
                _lastAckedInput = 0;
                _zoneGeneration++;
            }

            _zone = zone;
        }
    }

    /// <summary>Records an acknowledged snapshot sequence for the current zone.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeSnapshot(uint sequence)
    {
        lock (_sync)
        {
            return AcknowledgeSnapshotLocked(sequence);
        }
    }

    /// <summary>Records an acknowledged input sequence for the current zone.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeInput(uint sequence)
    {
        lock (_sync)
        {
            return AcknowledgeInputLocked(sequence);
        }
    }

    /// <summary>
    /// Applies an acknowledgement only when it belongs to the observed zone.
    /// </summary>
    /// <param name="snapshotSequence">The newest snapshot baseline the client adopted, or zero for none.</param>
    /// <param name="inputSequence">The newest input sequence the client applied, or zero for none.</param>
    /// <param name="zone">The zone the sequences belong to; empty means the current zone.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced either baseline.</returns>
    /// <remarks>
    /// The zone check and both watermark updates run under one lock, so a zone change cannot interleave
    /// between them and an acknowledgement from the zone the session left cannot become the baseline of the
    /// zone it entered.
    /// </remarks>
    public bool TryAcknowledge(uint snapshotSequence, uint inputSequence, ZoneId zone)
    {
        lock (_sync)
        {
            if (!zone.IsEmpty && zone != _zone)
            {
                return false;
            }

            var advanced = AcknowledgeSnapshotLocked(snapshotSequence);
            advanced |= AcknowledgeInputLocked(inputSequence);
            return advanced;
        }
    }

    /// <summary>Records an application-level round-trip sample.</summary>
    /// <param name="milliseconds">The sample; negative values are ignored.</param>
    public void RecordRoundTrip(int milliseconds)
    {
        if (milliseconds < 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_roundTripMilliseconds > 0)
            {
                _jitterMilliseconds = Math.Abs(milliseconds - _roundTripMilliseconds);
            }

            _roundTripMilliseconds = milliseconds;
        }
    }

    /// <summary>Records the measured inbound bandwidth.</summary>
    /// <param name="bytesPerSecond">The sample; negative values are ignored.</param>
    public void RecordBandwidth(long bytesPerSecond)
    {
        if (bytesPerSecond < 0)
        {
            return;
        }

        lock (_sync)
        {
            _bytesPerSecond = bytesPerSecond;
        }
    }

    /// <summary>Releases every session fact for the session.</summary>
    /// <remarks>
    /// The tick-side chunks and aliases are not reachable from here; the composition that drains the
    /// session also unregisters the <c>ObserverInterest</c>, which releases them.
    /// </remarks>
    public void Release()
    {
        lock (_sync)
        {
            _lastAckedSnapshot = 0;
            _lastAckedInput = 0;
            _roundTripMilliseconds = 0;
            _jitterMilliseconds = 0;
            _bytesPerSecond = 0;
            _zone = ZoneId.Empty;
            _zoneGeneration++;
        }
    }

    private bool AcknowledgeSnapshotLocked(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedSnapshot)
        {
            return false;
        }

        _lastAckedSnapshot = sequence;
        return true;
    }

    private bool AcknowledgeInputLocked(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedInput)
        {
            return false;
        }

        _lastAckedInput = sequence;
        return true;
    }
}
