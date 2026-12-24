using CryBits.Contracts.Components;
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
/// <param name="Pending">
/// The aliases that still had a deferred change when the snapshot was built, so their acknowledged
/// freshness must not advance past it.
/// </param>
/// <param name="Despawns">The aliases the snapshot retires.</param>
/// <param name="SentInventory">The owner's inventory state encoded in this snapshot, if any.</param>
/// <param name="SentInventorySlotMask">Bitmask of inventory slots touched by this snapshot.</param>
internal sealed record SentSnapshot(
    uint Sequence,
    long Tick,
    bool Keyframe,
    (EntityHandle Handle, WireEntityId Alias)[] Spawns,
    WireEntityId[] Pending,
    WireEntityId[] Despawns,
    InventoryState? SentInventory = null,
    uint SentInventorySlotMask = 0);

/// <summary>
/// The last keyframe payload one observer was answered with.
/// </summary>
/// <param name="Zone">The zone the payload describes.</param>
/// <param name="Tick">The tick the payload was produced on.</param>
/// <param name="Sequence">The snapshot sequence the payload carries.</param>
/// <param name="Payload">The exact generated <c>KeyframeResponse</c> payload bytes.</param>
internal readonly record struct CachedKeyframe(
    ZoneId Zone,
    long Tick,
    uint Sequence,
    ReadOnlyMemory<byte> Payload);

/// <summary>
/// The replication bookkeeping of one observer: its snapshot sequence, its acknowledged baseline, the
/// aliases the client provably knows, their freshness, and the flow facts.
/// </summary>
/// <remarks>
/// <para>
/// The baseline is the <b>last acknowledged</b> snapshot, never the last sent one. The snapshot
/// lane coalesces payloads (ADR-039), so a sent snapshot can be replaced by a newer one before it is
/// flushed; a delta encoded against an unacknowledged snapshot would therefore lose the changes of the
/// superseded frame. Encoding against the acknowledged baseline makes every snapshot independently
/// reconstructible, which is why the builder recomputes from the journal on every tick.
/// </para>
/// <para>
/// The client's known alias set advances only when a snapshot is acknowledged. An acknowledgement names
/// the newest snapshot the client applied; the earlier unacknowledged snapshots in the ring may have been
/// lost, so only the acknowledged snapshot is applied to the known set and its freshness. Its content is
/// sufficient because every snapshot encodes against the acknowledged baseline. A spawn the client never
/// received is re-spawned by the next delta instead of being assumed known.
/// </para>
/// <para>
/// A despawn is emitted for every alias the client provably or possibly holds: the acknowledged known
/// set plus aliases spawned by unacknowledged snapshots. The extra despawns are harmless for a client
/// that missed the spawn and close the ghost left by one that received it, including an interest churn
/// or respawn that reuses a durable key under a new alias within a round trip.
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
    private readonly Dictionary<WireEntityId, EntityHandle> _possible = [];
    private readonly Dictionary<WireEntityId, long> _freshness = [];
    private readonly List<WireEntityId> _freshnessScratch = [];
    private readonly List<(WireEntityId Alias, long Tick)> _pendingScratch = [];
    private readonly Dictionary<WireEntityId, int> _invariantFailures = [];
    private readonly HashSet<WireEntityId> _quarantined = [];
    private readonly Dictionary<WireEntityId, int> _deferred = [];

    private int _start;
    private int _count;
    private uint _nextSequence = 1;
    private uint _newestSent;
    private uint _ackedSequence;
    private long _baselineTick = -1;
    private bool _hasBaseline;
    private bool _resyncRequired;
    private uint _keyframeOutstanding;
    private bool _keyframeOutstandingReliable;
    private long _keyframeOutstandingTick;
    private long _lastKeyframeResponseTick = -1;
    private long _lastKeyframeHandledTick = -1;
    private CachedKeyframe? _keyframeCache;
    private InventoryState? _ackedInventory;

    /// <summary>The last inventory state the client provably acknowledged for its own character.</summary>
    internal InventoryState? AckedInventory => _ackedInventory;

    /// <summary>
    /// Bitmask of inventory slots modified by any unacknowledged snapshot still in flight.
    /// Re-emitting these slots prevents ghost items when a slot is set and cleared within one RTT.
    /// </summary>
    internal uint UnackedInventorySlotMask()
    {
        uint mask = 0;
        for (var offset = 0; offset < _count; offset++)
        {
            SentSnapshot entry = _sent[(_start + offset) % _sent.Length]
                ?? throw new InvalidOperationException("A sent snapshot slot is empty.");
            mask |= entry.SentInventorySlotMask;
        }

        return mask;
    }

    /// <summary>The aliases the client provably knows, mapped to the entity handle they name.</summary>
    /// <remarks>
    /// A read-only view: the ledger owns the binding set and only an acknowledgement advances it.
    /// </remarks>
    public IReadOnlyDictionary<WireEntityId, EntityHandle> Known => _known;

    /// <summary>The mutable known set, for the builder's own bookkeeping.</summary>
    internal Dictionary<WireEntityId, EntityHandle> KnownBinding => _known;

    /// <summary>
    /// The aliases the client may hold: the acknowledged known set plus aliases spawned by snapshots
    /// the client has not acknowledged yet.
    /// </summary>
    /// <remarks>
    /// A spawn the client received from an unacknowledged snapshot cannot be forgotten until a snapshot
    /// carrying its despawn is acknowledged, or the client would keep a ghost the server never despawns.
    /// Every alias in the acknowledged known set is always present here.
    /// </remarks>
    internal IReadOnlyDictionary<WireEntityId, EntityHandle> PossibleBinding => _possible;

    /// <summary>The next snapshot sequence this observer will use.</summary>
    public uint NextSequence => _nextSequence;

    /// <summary>The number of snapshots built but not acknowledged yet.</summary>
    public int Backlog => _count;

    /// <summary>The tick of the acknowledged baseline, or -1 when there is none.</summary>
    public long BaselineTick => _baselineTick;

    /// <summary>Returns whether the observer has an acknowledged baseline.</summary>
    public bool HasBaseline => _hasBaseline;

    /// <summary>The number of aliases quarantined because the server cannot encode them.</summary>
    /// <remarks>
    /// A quarantined alias is skipped instead of failing every snapshot of the observer, so one
    /// unencodable entity cannot stall the whole session. Aliases are never reused, so the quarantine is
    /// permanent for the alias; a replacement entity receives a fresh alias and a clean slate.
    /// </remarks>
    public int QuarantinedCount => _quarantined.Count;

    /// <summary>Returns whether an alias is quarantined.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <returns><see langword="true"/> when the alias is skipped instead of encoded.</returns>
    public bool IsQuarantined(WireEntityId alias) => _quarantined.Contains(alias);

    /// <summary>The largest waiting count tracked for one alias.</summary>
    private const int MaxDeferredCount = 8;

    /// <summary>Returns how many consecutive snapshots deferred an alias.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <returns>The waiting count; zero when the alias was never deferred or was recently sent.</returns>
    internal int DeferredCount(WireEntityId alias) =>
        _deferred.TryGetValue(alias, out int count) ? count : 0;

    /// <summary>Updates the waiting counts after one built snapshot.</summary>
    /// <param name="encoded">The aliases the snapshot carried or retired.</param>
    /// <param name="deferred">The aliases the snapshot's bandwidth budget postponed.</param>
    internal void UpdateWaiting(ReadOnlySpan<WireEntityId> encoded, ReadOnlySpan<WireEntityId> deferred)
    {
        for (var index = 0; index < encoded.Length; index++)
        {
            _deferred.Remove(encoded[index]);
        }

        for (var index = 0; index < deferred.Length; index++)
        {
            WireEntityId alias = deferred[index];
            int count = DeferredCount(alias);
            _deferred[alias] = count >= MaxDeferredCount ? MaxDeferredCount : count + 1;
        }
    }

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

        int index = IndexOfSequence(acked);
        if (index < 0)
        {
            // The acknowledged sequence left the ring before it was acknowledged, so the known set can
            // no longer be reconstructed: only a keyframe can restore the client.
            _resyncRequired = true;
            _hasBaseline = false;
            return true;
        }

        SentSnapshot acknowledged = _sent[(_start + index) % _sent.Length]
            ?? throw new InvalidOperationException("A sent snapshot slot is empty.");

        // Only the snapshot the client acknowledged is provably received. The snapshots before it in the
        // ring may have been lost: their applicable content is already repeated by the acknowledged
        // snapshot (every snapshot encodes against the acknowledged baseline), while applying their
        // deferral decisions would mark changes the client never received as delivered.
        Apply(in acknowledged);
        _ackedSequence = acknowledged.Sequence;
        _baselineTick = acknowledged.Tick;
        _hasBaseline = true;

        for (var pop = 0; pop <= index; pop++)
        {
            Pop();
        }

        RebuildPossible();
        return RequiresKeyframe(observer);
    }

    /// <summary>Returns the ring offset of one sent snapshot sequence, or -1 when it is absent.</summary>
    /// <param name="sequence">The snapshot sequence to locate.</param>
    /// <returns>The offset from the oldest retained entry, or -1.</returns>
    private int IndexOfSequence(uint sequence)
    {
        for (var offset = 0; offset < _count; offset++)
        {
            SentSnapshot entry = _sent[(_start + offset) % _sent.Length]
                ?? throw new InvalidOperationException("A sent snapshot slot is empty.");
            if (entry.Sequence == sequence)
            {
                return offset;
            }

            if (entry.Sequence > sequence)
            {
                break;
            }
        }

        return -1;
    }

    /// <summary>Rebuilds the possible client binding set from the acknowledged state and unacknowledged ring.</summary>
    private void RebuildPossible()
    {
        _possible.Clear();
        foreach (var pair in _known)
        {
            _possible[pair.Key] = pair.Value;
        }

        for (var offset = 0; offset < _count; offset++)
        {
            SentSnapshot entry = _sent[(_start + offset) % _sent.Length]
                ?? throw new InvalidOperationException("A sent snapshot slot is empty.");
            for (var index = 0; index < entry.Spawns.Length; index++)
            {
                _possible[entry.Spawns[index].Alias] = entry.Spawns[index].Handle;
            }
        }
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

    /// <summary>
    /// Returns whether the only reason for a keyframe is one that is already on its way and was sent less
    /// than <paramref name="resendTicks"/> ago.
    /// </summary>
    internal bool AwaitsKeyframe(ObserverInterest observer, long tick, int resendTicks) =>
        !_resyncRequired
        && !observer.RequiresKeyframe
        && _keyframeOutstanding != 0
        && _ackedSequence < _keyframeOutstanding
        && tick - _keyframeOutstandingTick < resendTicks;

    /// <summary>
    /// Returns whether a reliable keyframe for this zone is already on its way and was sent less than
    /// <paramref name="resendTicks"/> ago.
    /// </summary>
    internal bool AwaitsReliableKeyframe(ObserverInterest observer, long tick, int resendTicks) =>
        _keyframeOutstandingReliable && AwaitsKeyframe(observer, tick, resendTicks);

    /// <summary>Returns the cached keyframe for <paramref name="zone"/>, or default when none exists.</summary>
    internal CachedKeyframe CachedKeyframeFor(ZoneId zone) =>
        _keyframeCache is { } entry && entry.Zone == zone ? entry : default;

    /// <summary>Returns whether a keyframe response for <paramref name="zone"/> was sent inside the minimum interval.</summary>
    internal bool IsWithinKeyframeInterval(ZoneId zone, long tick, int minimumIntervalTicks) =>
        _keyframeCache is { } entry
        && entry.Zone == zone
        && minimumIntervalTicks > 0
        && tick - _lastKeyframeResponseTick < minimumIntervalTicks;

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
    /// <param name="pending">The aliases whose deferred change must keep an older freshness.</param>
    /// <param name="despawns">The despawned aliases.</param>
    /// <param name="reliableKeyframe">Whether a keyframe was sent on the reliable channel.</param>
    /// <param name="sentInventory">The owner's inventory state encoded in this snapshot, if any.</param>
    /// <param name="sentInventorySlotMask">Bitmask of inventory slots touched by this snapshot.</param>
    internal void Record(
        uint sequence,
        long tick,
        bool keyframe,
        (EntityHandle Handle, WireEntityId Alias)[] spawns,
        WireEntityId[] pending,
        WireEntityId[] despawns,
        bool reliableKeyframe = false,
        InventoryState? sentInventory = null,
        uint sentInventorySlotMask = 0)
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
        _sent[slot] = new SentSnapshot(
            sequence,
            tick,
            keyframe,
            spawns,
            pending,
            despawns,
            sentInventory,
            sentInventorySlotMask);
        _count++;

        // Deltas wait for the first unconfirmed keyframe, not the newest one: a client a round trip behind
        // would otherwise never catch up with the keyframes built while its acknowledgement travels.
        if (keyframe)
        {
            _keyframeOutstandingTick = tick;
            if (reliableKeyframe)
            {
                _keyframeOutstandingReliable = true;
            }
        }

        if (keyframe && _keyframeOutstanding == 0)
        {
            _keyframeOutstanding = sequence;
        }

        for (var index = 0; index < spawns.Length; index++)
        {
            _possible[spawns[index].Alias] = spawns[index].Handle;
        }

        if (sequence > _newestSent)
        {
            _newestSent = sequence;
        }
    }

    /// <summary>Gets the last keyframe payload this observer was answered with.</summary>
    /// <param name="zone">The zone the builder replicates.</param>
    /// <param name="tick">The tick the request arrived on.</param>
    /// <param name="minimumIntervalTicks">
    /// The number of ticks inside which a cached payload is replayed instead of rebuilding; zero always
    /// rebuilds.
    /// </param>
    /// <param name="cached">The cached payload to replay, when the method returns <see langword="true"/>.</param>
    /// <param name="alreadySentThisTick">
    /// Whether a keyframe payload was already handed out on <paramref name="tick"/>, so this answer is a
    /// duplicate of a frame that is already queued on the reliable channel.
    /// </param>
    /// <returns><see langword="true"/> when the cached payload answers the request.</returns>
    /// <remarks>
    /// <para>
    /// A keyframe is a full zone snapshot, so rebuilding one for every repeat request would let a 20-byte
    /// control message drive unbounded encode and bandwidth work. Inside the interval the last encoded
    /// payload is replayed instead: the client gets a complete, already valid keyframe and the server does
    /// no encoding. A request after the interval, or a request with no cache (first request, zone change,
    /// alias reset), rebuilds.
    /// </para>
    /// <para>
    /// The cache is zone-tagged and holds exactly one payload. A request for another zone, or an
    /// invalidated cache, falls through to a fresh build.
    /// </para>
    /// </remarks>
    internal bool TryReplayKeyframe(
        ZoneId zone,
        long tick,
        int minimumIntervalTicks,
        out CachedKeyframe cached,
        out bool alreadySentThisTick)
    {
        cached = default;
        alreadySentThisTick = false;

        if (_keyframeCache is not { } entry
            || entry.Zone != zone
            || minimumIntervalTicks <= 0
            || tick - _lastKeyframeResponseTick >= minimumIntervalTicks)
        {
            return false;
        }

        cached = entry;
        alreadySentThisTick = _lastKeyframeHandledTick == tick;
        _lastKeyframeHandledTick = tick;
        return true;
    }

    /// <summary>Remembers the keyframe payload a committed response carried and starts the pacing window.</summary>
    /// <param name="zone">The zone the payload describes.</param>
    /// <param name="tick">The tick the payload was produced on.</param>
    /// <param name="sequence">The snapshot sequence the payload carries.</param>
    /// <param name="payload">The exact generated <c>KeyframeResponse</c> payload bytes.</param>
    /// <remarks>
    /// Called only after the payload was encoded and fit the response limit, so a failed build never
    /// starts the window and never replaces a usable cache with nothing.
    /// </remarks>
    internal void RecordKeyframeResponse(ZoneId zone, long tick, uint sequence, ReadOnlyMemory<byte> payload)
    {
        _keyframeCache = new CachedKeyframe(zone, tick, sequence, payload);
        _lastKeyframeResponseTick = tick;
        _lastKeyframeHandledTick = tick;
    }

    /// <summary>Drops the cached keyframe payload, forcing the next request to rebuild.</summary>
    /// <remarks>
    /// A zone change and an alias reset invalidate every alias the cached keyframe binds, so replaying it
    /// would hand the client a snapshot for a world it no longer observes.
    /// </remarks>
    internal void InvalidateKeyframeCache()
    {
        _keyframeCache = null;
        _lastKeyframeResponseTick = -1;
        _lastKeyframeHandledTick = -1;
    }

    /// <summary>Counts one invariant failure for an alias and quarantines it at the threshold.</summary>
    /// <param name="alias">The session-scoped alias that cannot be encoded.</param>
    /// <param name="threshold">The number of consecutive failures that quarantines the alias.</param>
    /// <returns><see langword="true"/> when this failure quarantined the alias.</returns>
    internal bool RegisterInvariantFailure(WireEntityId alias, int threshold)
    {
        _invariantFailures.TryGetValue(alias, out int failures);
        failures++;
        _invariantFailures[alias] = failures;

        if (failures < threshold)
        {
            return false;
        }

        return _quarantined.Add(alias);
    }

    /// <summary>Clears the consecutive invariant failures of an alias after a successful encode.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    internal void ClearInvariantFailures(WireEntityId alias) => _invariantFailures.Remove(alias);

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
        _keyframeOutstandingReliable = false;
        _known.Clear();
        _possible.Clear();
        _freshness.Clear();
        _freshnessScratch.Clear();
        _pendingScratch.Clear();
        _invariantFailures.Clear();
        _quarantined.Clear();
        _deferred.Clear();
        _lastKeyframeResponseTick = -1;
        _lastKeyframeHandledTick = -1;
        _keyframeCache = null;
        _ackedInventory = null;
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
            _ackedInventory = entry.SentInventory;
            for (var index = 0; index < entry.Spawns.Length; index++)
            {
                WireEntityId alias = entry.Spawns[index].Alias;
                _known[alias] = entry.Spawns[index].Handle;
                _freshness[alias] = entry.Tick;
            }

            _resyncRequired = false;
            if (_keyframeOutstanding != 0 && entry.Sequence >= _keyframeOutstanding)
            {
                _keyframeOutstanding = 0;
                _keyframeOutstandingReliable = false;
            }

            return;
        }

        if (entry.SentInventory is { } inventory)
        {
            _ackedInventory = inventory;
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
            WireEntityId alias = entry.Despawns[index];
            _known.Remove(alias);
            _freshness.Remove(alias);
            _invariantFailures.Remove(alias);
            _quarantined.Remove(alias);
            _deferred.Remove(alias);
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
