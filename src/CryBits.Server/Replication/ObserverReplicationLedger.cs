using CryBits.Core.Ids;
using CryBits.Server.Interest;

namespace CryBits.Server.Replication;

/// <summary>
/// One snapshot the server built for an observer and has not seen acknowledged yet.
/// </summary>
/// <param name="Sequence">The snapshot sequence the client will acknowledge.</param>
/// <param name="Tick">The simulation tick the snapshot describes.</param>
/// <param name="Keyframe">Whether the snapshot replaces the client's whole live set.</param>
/// <param name="Spawns">The entity handles and aliases the snapshot introduces.</param>
/// <param name="Updates">The aliases whose component state the snapshot brought up to date.</param>
/// <param name="Pending">
/// The aliases that still had a deferred change when the snapshot was built, so their acknowledged
/// freshness must not advance past it.
/// </param>
/// <param name="Despawns">The aliases the snapshot retires.</param>
internal sealed record SentSnapshot(
    uint Sequence,
    long Tick,
    bool Keyframe,
    (EntityHandle Handle, WireEntityId Alias)[] Spawns,
    WireEntityId[] Updates,
    WireEntityId[] Pending,
    WireEntityId[] Despawns);

/// <summary>
/// The replication bookkeeping of one observer: its snapshot sequence, its acknowledged baseline, the
/// aliases the client provably knows, their freshness, and the flow facts.
/// </summary>
/// <remarks>
/// <para>
/// The baseline is the <b>last acknowledged</b> snapshot, never the last sent one. The QUIC snapshot
/// lane coalesces payloads (ADR-039), so a sent snapshot can be replaced by a newer one before it is
/// flushed; a delta encoded against an unacknowledged snapshot would therefore lose the changes of the
/// superseded frame. Encoding against the acknowledged baseline makes every snapshot independently
/// reconstructible, which is why the builder recomputes from the journal on every tick.
/// </para>
/// <para>
/// The client's known alias set advances only when a snapshot is acknowledged. A spawn the client never
/// received is re-spawned by the next delta instead of being assumed known, and a despawn is emitted
/// only for an alias the client provably holds.
/// </para>
/// <para>
/// <b>Freshness</b> is the second half of the ack contract. Bandwidth deferral can omit one entity's
/// update from a snapshot the client then acknowledges, so the acknowledged baseline alone overstates
/// what the client knows about that entity. Each known alias therefore carries the tick its state is
/// complete at, advanced only when a snapshot that carried it is acknowledged. The builder replays the
/// journal from the oldest freshness, which is what makes a deferred update loss-free instead of a
/// permanent desync.
/// </para>
/// <para>
/// A keyframe is authoritative: it resets the known set and the freshness on acknowledgement and clears
/// the resynchronize flag. Until it is acknowledged no delta is built, because the client has not adopted
/// the new state yet.
/// </para>
/// <para>
/// The ledger is not thread-safe. It is owned by the tick thread that owns the observer.
/// </para>
/// </remarks>
public sealed class ObserverReplicationLedger
{
    /// <summary>The number of unacknowledged snapshots retained for baseline bookkeeping.</summary>
    /// <remarks>
    /// A client that lets more snapshots than this go unacknowledged can no longer be replayed, so the
    /// next snapshot is a keyframe. The bound is what keeps a losing client from growing server state.
    /// </remarks>
    public const int MaxUnacknowledgedSnapshots = 64;

    private readonly SentSnapshot?[] _sent = new SentSnapshot?[MaxUnacknowledgedSnapshots];
    private readonly Dictionary<WireEntityId, EntityHandle> _known = [];
    private readonly Dictionary<WireEntityId, long> _freshness = [];
    private readonly List<WireEntityId> _freshnessScratch = [];
    private readonly List<(WireEntityId Alias, long Tick)> _pendingScratch = [];

    private int _start;
    private int _count;
    private uint _nextSequence = 1;
    private uint _newestSent;
    private uint _ackedSequence;
    private long _baselineTick = -1;
    private bool _hasBaseline;
    private bool _resyncRequired;
    private uint _keyframeOutstanding;

    /// <summary>The aliases the client provably knows, mapped to the entity handle they name.</summary>
    /// <remarks>
    /// A read-only view: the ledger owns the binding set and only an acknowledgement advances it.
    /// </remarks>
    public IReadOnlyDictionary<WireEntityId, EntityHandle> Known => _known;

    /// <summary>The mutable known set, for the builder's own bookkeeping.</summary>
    internal Dictionary<WireEntityId, EntityHandle> KnownBinding => _known;

    /// <summary>The next snapshot sequence this observer will use.</summary>
    public uint NextSequence => _nextSequence;

    /// <summary>The number of snapshots built but not acknowledged yet.</summary>
    public int Backlog => _count;

    /// <summary>The tick of the acknowledged baseline, or -1 when there is none.</summary>
    public long BaselineTick => _baselineTick;

    /// <summary>Returns whether the observer has an acknowledged baseline.</summary>
    public bool HasBaseline => _hasBaseline;

    /// <summary>Returns the tick at which the client's state of an alias is complete.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <returns>The freshness tick, or -1 when the alias is not known.</returns>
    internal long FreshnessOf(WireEntityId alias) =>
        _freshness.TryGetValue(alias, out long tick) ? tick : -1;

    /// <summary>
    /// Returns the oldest tick the builder must replay to bring every known alias up to date.
    /// </summary>
    /// <param name="baselineTick">The acknowledged baseline tick.</param>
    /// <returns>The oldest replay tick, or <paramref name="baselineTick"/> when nothing is stale.</returns>
    internal long ReplayTick(long baselineTick)
    {
        long oldest = baselineTick;
        foreach (var pair in _freshness)
        {
            if (pair.Value < oldest)
            {
                oldest = pair.Value;
            }
        }

        return oldest;
    }

    /// <summary>
    /// Consumes the observer's acknowledgement watermark and returns whether the next snapshot must be a
    /// keyframe.
    /// </summary>
    /// <param name="observer">The observer whose ack watermark is the authority.</param>
    /// <returns><see langword="true"/> when a keyframe is required.</returns>
    internal bool Reconcile(ObserverInterest observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        uint acked = observer.LastAckedSnapshot;

        if (acked == 0)
        {
            _hasBaseline = false;
            return true;
        }

        if (acked <= _ackedSequence)
        {
            return RequiresKeyframe(observer);
        }

        if (acked > _newestSent)
        {
            // The client acknowledged a snapshot this ledger never built. Nothing about its state can
            // be trusted, so the next snapshot must rebuild it from scratch.
            _resyncRequired = true;
            _hasBaseline = false;
            return true;
        }

        var advanced = false;
        while (_count > 0)
        {
            SentSnapshot entry = _sent[_start] ?? throw new InvalidOperationException("A sent snapshot slot is empty.");
            if (entry.Sequence > acked)
            {
                break;
            }

            Apply(in entry);
            _ackedSequence = entry.Sequence;
            _baselineTick = entry.Tick;
            _hasBaseline = true;
            advanced = true;
            Pop();
        }

        if (!advanced)
        {
            // The acknowledged sequence left the ring before it was acknowledged, so the known set can
            // no longer be reconstructed: only a keyframe can restore the client.
            _resyncRequired = true;
            _hasBaseline = false;
        }

        return RequiresKeyframe(observer);
    }

    /// <summary>Returns whether the next snapshot must be a keyframe.</summary>
    /// <param name="observer">The observer whose keyframe request flag is read.</param>
    /// <returns><see langword="true"/> when a keyframe is required.</returns>
    internal bool RequiresKeyframe(ObserverInterest observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        return _resyncRequired
            || !_hasBaseline
            || observer.RequiresKeyframe
            || (_keyframeOutstanding != 0 && _ackedSequence < _keyframeOutstanding);
    }

    /// <summary>Allocates the sequence of the next snapshot.</summary>
    /// <returns>The sequence the next snapshot carries.</returns>
    internal uint AllocateSequence()
    {
        uint sequence = _nextSequence;
        _nextSequence++;
        return sequence;
    }

    /// <summary>Records a built snapshot until the client acknowledges it.</summary>
    /// <param name="sequence">The snapshot sequence.</param>
    /// <param name="tick">The simulation tick the snapshot describes.</param>
    /// <param name="keyframe">Whether the snapshot is a keyframe.</param>
    /// <param name="spawns">The spawned entity handles and aliases.</param>
    /// <param name="updates">The aliases the snapshot brought up to date.</param>
    /// <param name="pending">The aliases whose deferred change must keep an older freshness.</param>
    /// <param name="despawns">The despawned aliases.</param>
    internal void Record(
        uint sequence,
        long tick,
        bool keyframe,
        (EntityHandle Handle, WireEntityId Alias)[] spawns,
        WireEntityId[] updates,
        WireEntityId[] pending,
        WireEntityId[] despawns)
    {
        if (_count == _sent.Length)
        {
            SentSnapshot evicted = _sent[_start] ?? throw new InvalidOperationException("A sent snapshot slot is empty.");
            if (evicted.Sequence > _ackedSequence)
            {
                // An unacknowledged snapshot leaves the ring: the known set can no longer be replayed.
                _resyncRequired = true;
                _hasBaseline = false;
            }

            Pop();
        }

        int slot = (_start + _count) % _sent.Length;
        _sent[slot] = new SentSnapshot(sequence, tick, keyframe, spawns, updates, pending, despawns);
        _count++;

        if (keyframe)
        {
            _keyframeOutstanding = sequence;
        }

        if (sequence > _newestSent)
        {
            _newestSent = sequence;
        }
    }

    /// <summary>Marks the observer as needing a full resynchronization.</summary>
    internal void MarkResync()
    {
        _resyncRequired = true;
        _hasBaseline = false;
    }

    /// <summary>Releases the ledger when the session ends.</summary>
    internal void Clear()
    {
        Array.Clear(_sent, 0, _sent.Length);
        _start = 0;
        _count = 0;
        _nextSequence = 1;
        _newestSent = 0;
        _ackedSequence = 0;
        _baselineTick = -1;
        _hasBaseline = false;
        _resyncRequired = false;
        _keyframeOutstanding = 0;
        _known.Clear();
        _freshness.Clear();
        _freshnessScratch.Clear();
        _pendingScratch.Clear();
    }

    /// <summary>Applies one acknowledged snapshot to the known alias set and its freshness.</summary>
    /// <param name="entry">The acknowledged snapshot record.</param>
    private void Apply(in SentSnapshot entry)
    {
        if (entry.Keyframe)
        {
            // A keyframe is authoritative: the client replaced every alias binding with this live set.
            _known.Clear();
            _freshness.Clear();
            for (var index = 0; index < entry.Spawns.Length; index++)
            {
                WireEntityId alias = entry.Spawns[index].Alias;
                _known[alias] = entry.Spawns[index].Handle;
                _freshness[alias] = entry.Tick;
            }

            _resyncRequired = false;
            if (_keyframeOutstanding == entry.Sequence)
            {
                _keyframeOutstanding = 0;
            }

            return;
        }

        for (var index = 0; index < entry.Spawns.Length; index++)
        {
            WireEntityId alias = entry.Spawns[index].Alias;
            _known[alias] = entry.Spawns[index].Handle;
            _freshness[alias] = entry.Tick;
        }

        // Every known alias the snapshot did not defer is complete as of this tick: a change the client
        // never had cannot exist for it, and a change it did have travelled in this snapshot.
        _freshnessScratch.Clear();
        _freshnessScratch.AddRange(_freshness.Keys);

        _pendingScratch.Clear();
        for (var index = 0; index < entry.Pending.Length; index++)
        {
            WireEntityId alias = entry.Pending[index];
            if (_freshness.TryGetValue(alias, out long previous))
            {
                _pendingScratch.Add((alias, previous));
            }
        }

        for (var index = 0; index < _freshnessScratch.Count; index++)
        {
            _freshness[_freshnessScratch[index]] = entry.Tick;
        }

        for (var index = 0; index < _pendingScratch.Count; index++)
        {
            _freshness[_pendingScratch[index].Alias] = _pendingScratch[index].Tick;
        }

        for (var index = 0; index < entry.Despawns.Length; index++)
        {
            _known.Remove(entry.Despawns[index]);
            _freshness.Remove(entry.Despawns[index]);
        }
    }

    /// <summary>Removes the oldest retained snapshot record.</summary>
    private void Pop()
    {
        _sent[_start] = null;
        _start = (_start + 1) % _sent.Length;
        _count--;
    }
}
