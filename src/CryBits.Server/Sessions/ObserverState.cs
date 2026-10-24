using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Protocol.Snapshots;

namespace CryBits.Server.Sessions;

/// <summary>
/// What one session observes of the world and what it has acknowledged.
/// </summary>
/// <remarks>
/// <para>
/// The observer state belongs to the session actor. It is never shared with the simulation, and no
/// transport callback writes it: the actor updates it while processing its own inbox at a tick boundary.
/// </para>
/// <para>
/// Round-trip and jitter are application-level estimates derived from acknowledgement sequences, not
/// transport counters. A transport may report zero for both; the server does not invent an estimate from
/// a local clock.
/// </para>
/// </remarks>
public sealed class ObserverState
{
    private readonly HashSet<ChunkCoord> _visibleChunks = [];
    private uint _lastAckedSnapshot;
    private uint _lastAckedInput;

    /// <summary>The zone the session is in, or <see cref="ZoneId.Empty"/> before entry.</summary>
    public ZoneId Zone { get; private set; } = ZoneId.Empty;

    /// <summary>The chunks currently visible to the session.</summary>
    public IReadOnlyCollection<ChunkCoord> VisibleChunks => _visibleChunks;

    /// <summary>The alias table of the session's replica.</summary>
    public SnapshotAliasTable Aliases { get; } = new();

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
    public void EnterZone(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        Zone = zone;
    }

    /// <summary>Replaces the visible chunk set.</summary>
    /// <param name="chunks">The chunks to observe.</param>
    /// <returns>The number of chunks now visible.</returns>
    public int SetVisibleChunks(IEnumerable<ChunkCoord> chunks)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        _visibleChunks.Clear();
        _visibleChunks.UnionWith(chunks);
        return _visibleChunks.Count;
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

    /// <summary>Releases every alias and chunk reservation for the session.</summary>
    public void Release()
    {
        Aliases.Clear();
        _visibleChunks.Clear();
        _lastAckedSnapshot = 0;
        _lastAckedInput = 0;
        RoundTripMilliseconds = 0;
        JitterMilliseconds = 0;
        BytesPerSecond = 0;
        Zone = ZoneId.Empty;
    }

    /// <summary>Returns an immutable copy of the visible chunks for diagnostics.</summary>
    /// <returns>The visible chunks.</returns>
    public ImmutableArray<ChunkCoord> SnapshotVisibleChunks() => [.. _visibleChunks];
}
