using CryBits.Contracts.Events;
using CryBits.Contracts.Components;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Commands;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Interest;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using KeyframeRequestMessage = CryBits.Networking.Messages.KeyframeRequest;
using KeyframeResponseMessage = CryBits.Networking.Messages.KeyframeResponse;

namespace CryBits.Server.Replication;

/// <summary>
/// Builds the per-observer snapshots of one zone: spawns, updates, despawns, and keyframes.
/// </summary>
/// <remarks>
/// <para>
/// The builder is the only encoder of snapshot payloads. It reads the zone's world, journal, spatial
/// interest, and content, and never mutates any of them: encoding a snapshot cannot change the observer's
/// known or assigned alias set, the world, or the content catalog. The only state it owns is the
/// per-observer <see cref="ObserverReplicationLedger"/>.
/// </para>
/// <para>
/// <b>Baseline.</b> A delta is encoded against the observer's last <i>acknowledged</i> snapshot, never
/// against the last sent one (ADR-039 coalesces payloads). The builder therefore replays the W4-D journal
/// from the baseline tick on every tick, which makes a snapshot correct even when an earlier one was
/// superseded before it reached the client. When the baseline is unknown, older than the journal
/// retention window, or invalidated by an aborted tick, the snapshot becomes a keyframe.
/// </para>
/// <para>
/// <b>Spawns.</b> A spawn carries the entity's whole projected component set and is all-or-nothing: a
/// missing required component is an invariant failure for the whole snapshot, never a partial entity. An
/// entity that keeps failing is quarantined after
/// <see cref="SnapshotClientFlowPolicy.QuarantineAfterFailures"/> consecutive failures and then skipped,
/// so one unencodable entity cannot stall the observer's whole stream forever.
/// </para>
/// <para>
/// <b>Updates.</b> An update carries only the components that changed in the replayed frames and are
/// replicated for the entity's kind. The mask is derived from the encoded entries.
/// </para>
/// <para>
/// <b>Despawns.</b> A despawn is emitted only for an alias the client provably holds, and only once the
/// alias has left the interest set or was quarantined. Despawns are always sent, because a starved
/// despawn leaves a ghost entity the client can never remove.
/// </para>
/// <para>
/// <b>Order.</b> Records are encoded in ascending alias order, so identical world and tick input produce
/// identical bytes. The bandwidth planner decides which entities fit the budget; the encoded order is
/// canonical regardless of the planner's priority order.
/// </para>
/// <para>
/// <b>Delivery.</b> One payload is one complete snapshot (ADR-039a). The builder never fragments, and a
/// payload that would exceed the configured limit is a structured failure instead. Per-observer state
/// (the sent ring, the known set, the quarantine, and the pacing timestamp) advances only after the
/// payload was produced and, for a keyframe response, after it fit the response limit, so a failed build
/// can never leave the ledger believing it sent something.
/// </para>
/// <para>
/// The builder and its <see cref="SnapshotProjection"/> own reusable buffers. They are not thread-safe
/// and belong to the tick thread that owns the zone.
/// </para>
/// </remarks>
public sealed class SnapshotBuilder
{
    private const int RecordScratch = 64;
    private const int SnapshotPrefixBytes = SnapshotCodec.HeaderSize + (4 * sizeof(ushort));
    private const int DespawnRecordBytes = 4;

    private readonly ZoneState _zone;
    private readonly SnapshotProjection _projection;
    private readonly SnapshotCodecOptions _options;
    private readonly SnapshotClientFlowPolicy _flowPolicy;
    private readonly int _maxKeyframeResponseBytes;
    private readonly Dictionary<SessionId, ObserverReplicationLedger> _ledgers = [];
    private readonly Dictionary<WireEntityId, BitSet256> _changed = [];
    private readonly List<RecordCandidate> _records = [];
    private readonly List<SnapshotCandidate> _candidates = [];
    private readonly List<(EntityHandle Handle, WireEntityId Alias)> _spawnPairs = [];
    private readonly List<(EntityHandle Handle, WireEntityId Alias)> _despawnPairs = [];
    private readonly List<WireEntityId> _despawnAliases = [];
    private readonly List<WireEntityId> _pendingAliases = [];
    private readonly List<WireEntityId> _encodedAliases = [];
    private readonly List<WireEntityId> _deferredAliases = [];
    private readonly List<EntityHandle> _spawned = [];
    private bool[] _selected = new bool[RecordScratch];
    private readonly ArrayBufferWriter<byte> _payload = new(2048);

    private EntitySpawnSnapshot[] _spawns = new EntitySpawnSnapshot[RecordScratch];
    private EntityUpdateSnapshot[] _updates = new EntityUpdateSnapshot[RecordScratch];
    private EntityDespawnSnapshot[] _despawns = new EntityDespawnSnapshot[RecordScratch];

    /// <summary>Creates a builder for one zone.</summary>
    /// <param name="zone">The zone whose observers are replicated.</param>
    /// <param name="projection">The component projection; the default projection when omitted.</param>
    /// <param name="codecOptions">The codec limits; <see cref="SnapshotCodecOptions.Default"/> when omitted.</param>
    /// <param name="flowPolicy">The client-flow policy; <see cref="SnapshotClientFlowPolicy.Default"/> when omitted.</param>
    /// <param name="maxKeyframeResponseBytes">
    /// The largest keyframe payload this host will put in one response; <see cref="KeyframeCodec.MaxKeyframeBytes"/>
    /// when omitted or zero. A host may set a smaller soft cap than the protocol ceiling.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxKeyframeResponseBytes"/> is negative.</exception>
    public SnapshotBuilder(
        ZoneState zone,
        SnapshotProjection? projection = null,
        SnapshotCodecOptions? codecOptions = null,
        SnapshotClientFlowPolicy? flowPolicy = null,
        int maxKeyframeResponseBytes = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxKeyframeResponseBytes);

        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
        _projection = projection ?? new SnapshotProjection();
        _options = codecOptions ?? SnapshotCodecOptions.Default;
        _flowPolicy = flowPolicy ?? SnapshotClientFlowPolicy.Default;
        _flowPolicy.Validate();
        _maxKeyframeResponseBytes = maxKeyframeResponseBytes > 0
            ? Math.Min(maxKeyframeResponseBytes, KeyframeCodec.MaxKeyframeBytes)
            : KeyframeCodec.MaxKeyframeBytes;
    }

    /// <summary>The zone this builder replicates.</summary>
    public ZoneId Zone => _zone.Id;

    /// <summary>The component projection this builder encodes with.</summary>
    public SnapshotProjection Projection => _projection;

    /// <summary>The codec limits this builder encodes with.</summary>
    public SnapshotCodecOptions CodecOptions => _options;

    /// <summary>The client-flow policy this builder applies.</summary>
    public SnapshotClientFlowPolicy FlowPolicy => _flowPolicy;

    /// <summary>The largest keyframe payload a response may carry, in bytes.</summary>
    public int MaxKeyframeResponseBytes => _maxKeyframeResponseBytes;

    /// <summary>The number of observers with replication state.</summary>
    public int ObserverCount => _ledgers.Count;

    /// <summary>
    /// Builds the next snapshot for one observer.
    /// </summary>
    /// <param name="observer">The observer to build for; it must be registered in this builder's zone.</param>
    /// <param name="reliableKeyframe">
    /// Whether a keyframe travels reliably to this observer. It then holds the whole view, and nothing more is
    /// built while it is on its way.
    /// </param>
    /// <returns>The encoded snapshot, a skip decision, or a structured invariant failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The observer does not observe this builder's zone.</exception>
    /// <exception cref="InvalidOperationException">The zone has an open tick; call after the tick's frame is committed.</exception>
    public SnapshotBuildResult Build(ObserverInterest observer, bool reliableKeyframe = false) =>
        BuildCore(observer, forceKeyframe: false, reliableKeyframe);

    /// <summary>
    /// Answers one keyframe request with a full keyframe response, or a structured error.
    /// </summary>
    /// <param name="observer">The requesting observer.</param>
    /// <param name="requestPayload">
    /// The generated <c>KeyframeRequest</c> payload (wire id <c>9</c>), exactly as framed.
    /// </param>
    /// <returns>
    /// The encoded generated <c>KeyframeResponse</c> payload (wire id <c>10</c>) on success, or a
    /// structured failure. A request is always answered with one or the other; it is never ignored.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Repeat requests are coalesced without ever failing the client. A request that arrives inside
    /// <see cref="SnapshotClientFlowPolicy.KeyframeMinIntervalTicks"/> of the last response is answered by
    /// replaying the exact keyframe payload that response carried, so a benign retry costs no encoding and
    /// never becomes a session-fatal protocol error. A request with no replayable payload (the first one,
    /// or the first after a zone change or alias reset) always builds a fresh keyframe, even inside the
    /// interval.
    /// </para>
    /// <para>
    /// The per-observer ledger and the pacing window advance only when a fresh payload was encoded and fit
    /// the response limit, so a failed keyframe neither starts the window nor leaves the next build on a
    /// delta the client cannot apply.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The observer does not observe this builder's zone.</exception>
    public KeyframeResponseResult BuildKeyframeResponse(ObserverInterest observer, ReadOnlySpan<byte> requestPayload)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ThrowIfForeignObserver(observer);
        ThrowIfTickOpen();

        if (!MessageRegistry.TryRead(
                MessageIds.KeyframeRequest,
                requestPayload,
                out object? decoded,
                out ProtocolDecodeError decodeError))
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.MalformedRequest,
                decodeError.Detail ?? "The keyframe request payload is malformed.");
        }

        if (decoded is not KeyframeRequestMessage request)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.MalformedRequest,
                "The payload is not a generated keyframe request.");
        }

        if (request.ZoneId != _zone.Id.Value)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.ZoneMismatch,
                "The keyframe request names a zone the observer is not observing.");
        }

        ObserverReplicationLedger ledger = GetLedger(observer.Session);
        _ = ledger.Reconcile(observer);

        // A zone change or an alias reset invalidates every binding the cached payload carries.
        if (observer.RequiresKeyframe)
        {
            ledger.InvalidateKeyframeCache();
        }

        if (ledger.AwaitsReliableKeyframe(observer, _zone.Tick.Value, _flowPolicy.KeyframeResendTicks)
            || ledger.IsWithinKeyframeInterval(_zone.Id, _zone.Tick.Value, _flowPolicy.KeyframeMinIntervalTicks))
        {
            CachedKeyframe cached = ledger.CachedKeyframeFor(_zone.Id);
            return new KeyframeResponseResult(
                true,
                cached.Sequence,
                cached.Payload,
                KeyframeResponseErrorCode.None,
                default,
                string.Empty,
                Replayed: true,
                AlreadySentThisTick: true);
        }

        _hint = ComputeHint(observer);
        SnapshotDraft draft = Compose(
            observer,
            ledger,
            [],
            keyframe: true,
            slow: _hint.SuggestedSlowClient,
            reliableKeyframe: true);

        if (draft.Status == SnapshotBuildStatus.Invariant)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.Invariant,
                draft.Result.Error.ToString(),
                draft.Result.Error);
        }

        if (draft.Result.Payload.Length > _maxKeyframeResponseBytes)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.OversizeKeyframe,
                "The keyframe needs " + draft.Result.Payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the "
                    + _maxKeyframeResponseBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "-byte response limit.");
        }

        var response = new KeyframeResponseMessage(request.ZoneId, draft.Sequence, draft.Result.Payload);
        if (!GameplayEventSender.Instance.TryEncodeKeyframe(
                GameplayMessageIds.KeyframeResponse,
                response,
                out ReadOnlyMemory<byte> payload,
                out GameplayEventSendError sendError))
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.Invariant,
                sendError.ToString());
        }

        Commit(observer, ledger, in draft);

        // The pacing window starts only now: the payload exists, fits, and is about to be handed to the
        // sender. A failed build above never reaches this point.
        ledger.RecordKeyframeResponse(_zone.Id, _zone.Tick.Value, draft.Sequence, payload);

        return new KeyframeResponseResult(
            true,
            draft.Sequence,
            payload,
            KeyframeResponseErrorCode.None,
            default,
            string.Empty);
    }

    /// <summary>Returns the diagnostic state of one observer's ledger.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="ledger">The ledger when the observer has replicated at least once.</param>
    /// <returns><see langword="true"/> when the session has a ledger.</returns>
    public bool TryGetLedger(SessionId session, out ObserverReplicationLedger ledger) =>
        _ledgers.TryGetValue(session, out ledger!);

    /// <summary>Releases an observer when its session ends.</summary>
    /// <param name="session">The session identity.</param>
    /// <returns><see langword="true"/> when the observer had replication state.</returns>
    public bool Release(SessionId session)
    {
        if (!_ledgers.Remove(session, out var ledger))
        {
            return false;
        }

        ledger.Clear();
        return true;
    }

    /// <summary>Releases every observer of the zone.</summary>
    public void Release()
    {
        foreach (var ledger in _ledgers.Values)
        {
            ledger.Clear();
        }

        _ledgers.Clear();
    }

    /// <summary>The flow hint of the build in progress; scratch state of the tick thread.</summary>
    private SnapshotFlowHint _hint;

    private SnapshotBuildResult BuildCore(ObserverInterest observer, bool forceKeyframe, bool reliableKeyframe = false)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ThrowIfForeignObserver(observer);
        ThrowIfTickOpen();

        ObserverReplicationLedger ledger = GetLedger(observer.Session);
        bool keyframe = ledger.Reconcile(observer) || forceKeyframe;

        if (keyframe && reliableKeyframe && !forceKeyframe && ledger.AwaitsKeyframe(observer, _zone.Tick.Value, _flowPolicy.KeyframeResendTicks))
        {
            _hint = ComputeHint(observer);
            return Skipped(observer);
        }

        ImmutableArray<ReplicationFrame> frames = [];
        if (!keyframe)
        {
            // Deferral can leave one alias stale while the acknowledged baseline moves past its last
            // delivered update, so the replay starts at the oldest freshness, not at the baseline.
            long replayTick = ledger.ReplayTick(ledger.BaselineTick);
            if (!_zone.Journal.TryGetSince(new Tick(replayTick), out frames))
            {
                // The needed range left the retained window: only a keyframe can close the gap.
                keyframe = true;
            }
        }

        _hint = ComputeHint(observer);
        bool slow = _hint.SuggestedSlowClient;

        if (!keyframe && slow && _zone.Tick.Value % _flowPolicy.SlowClientIntervalTicks != 0)
        {
            return Skipped(observer);
        }

        SnapshotDraft draft = Compose(observer, ledger, frames, keyframe, slow, reliableKeyframe);
        if (draft.Status == SnapshotBuildStatus.Invariant)
        {
            return draft.Result;
        }

        Commit(observer, ledger, in draft);
        return draft.Result;
    }

    private SnapshotBuildResult Skipped(ObserverInterest observer) =>
        new(
            SnapshotBuildStatus.Skipped,
            0,
            observer.LastAckedSnapshot,
            (ulong)_zone.Tick.Value,
            0,
            0,
            0,
            0,
            0,
            ReadOnlyMemory<byte>.Empty,
            default,
            _hint)
        {
            Zone = _zone.Id,
        };

    /// <summary>
    /// Collects and encodes one snapshot without advancing the ledger.
    /// </summary>
    /// <param name="observer">The observer to encode for.</param>
    /// <param name="ledger">The observer's ledger, read for freshness and quarantine.</param>
    /// <param name="frames">The journal frames to replay for a delta; ignored for a keyframe.</param>
    /// <param name="keyframe">Whether to encode a full keyframe.</param>
    /// <param name="slow">Whether the reduced slow-client budget applies.</param>
    /// <param name="reliableKeyframe">Whether a keyframe has its own reliable lane and is not cut.</param>
    /// <returns>The encoded draft, or an invariant failure that must not be committed.</returns>
    private SnapshotDraft Compose(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        ImmutableArray<ReplicationFrame> frames,
        bool keyframe,
        bool slow,
        bool reliableKeyframe)
    {
        if (!keyframe)
        {
            AccumulateChanges(observer, ledger, frames);
        }

        _records.Clear();
        _spawnPairs.Clear();
        _despawnPairs.Clear();
        _despawnAliases.Clear();
        _pendingAliases.Clear();
        _encodedAliases.Clear();
        _deferredAliases.Clear();
        _spawned.Clear();

        foreach (WireEntityId alias in observer.AssignedAliases)
        {
            if (ledger.IsQuarantined(alias)
                || !observer.Aliases.TryResolve(alias, out EntityHandle handle, out EntityKey key))
            {
                continue;
            }

            bool isOwner = alias == observer.LocalPlayer;

            if (!keyframe && ledger.KnownBinding.ContainsKey(alias))
            {
                if (!_changed.TryGetValue(alias, out BitSet256 changed))
                {
                    continue;
                }

                AddUpdateRecord(
                    alias,
                    handle,
                    changed,
                    isOwner,
                    isOwner ? ledger.AckedInventory : null,
                    isOwner ? ledger.UnackedInventorySlotMask() : 0u);
                ledger.ClearInvariantFailures(alias);
                continue;
            }

            if (!TryAddSpawnRecord(alias, handle, key, isOwner, out SnapshotError spawnError))
            {
                if (!TryQuarantine(ledger, alias))
                {
                    return SnapshotDraft.Failed(Invariant(observer, spawnError));
                }

                continue;
            }

            ledger.ClearInvariantFailures(alias);
        }

        if (!keyframe)
        {
            // The possible set is the acknowledged live set plus aliases spawned by unacknowledged
            // snapshots the client may already hold. An alias that no longer resolves to the same handle
            // left the interest set, was destroyed, or was retired and reissued; a client that never
            // received the spawn ignores the despawn, and one that did is never left with a ghost.
            foreach (var pair in ledger.PossibleBinding)
            {
                if (observer.Aliases.TryResolve(pair.Key, out EntityHandle resolved) && resolved == pair.Value)
                {
                    continue;
                }

                _despawnPairs.Add((pair.Value, pair.Key));
            }
        }

        _despawnPairs.Sort(AliasPairOrder.Instance);

        // The quarantine count is a post-build fact: a failure in this very build may have quarantined an
        // alias, and the caller must see the state it will act on next.
        _hint = _hint with { QuarantinedEntities = ledger.QuarantinedCount };
        return Encode(observer, ledger, keyframe, slow, reliableKeyframe);
    }

    /// <summary>Registers one invariant failure and reports whether the alias is now quarantined.</summary>
    /// <param name="ledger">The observer's ledger.</param>
    /// <param name="alias">The alias that failed to encode.</param>
    /// <returns>
    /// <see langword="true"/> when the alias was quarantined and is skipped from now on;
    /// <see langword="false"/> for a transient failure, which still fails this snapshot.
    /// </returns>
    /// <remarks>
    /// Only a spawn can violate the wire contract: an update mask is derived from the entries that were
    /// actually written, so it can never reference a missing component. That is why the quarantine is
    /// reached from the spawn path and a quarantined alias is always one the client never received.
    /// </remarks>
    private bool TryQuarantine(ObserverReplicationLedger ledger, WireEntityId alias) =>
        ledger.RegisterInvariantFailure(alias, _flowPolicy.QuarantineAfterFailures);

    private SnapshotDraft Encode(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        bool keyframe,
        bool slow,
        bool reliableKeyframe)
    {
        int requestedBudget = slow ? observer.Budget.SlowClientBytes : observer.Budget.MaxSnapshotBytes;
        int fixedBytes = SnapshotPrefixBytes + (_despawnPairs.Count * DespawnRecordBytes);
        // A keyframe replaces the client's whole view, so one with a reliable lane of its own is never cut to a packet.
        int budgetBytes = Math.Max(
            0,
            (keyframe && reliableKeyframe ? _options.MaxSnapshotBytes : Math.Min(requestedBudget, _options.MaxSnapshotBytes)) - fixedBytes);

        SelectByBudget(observer, ledger, budgetBytes, out int deferred, out int bytesUsed);

        int spawnCount = 0;
        int updateCount = 0;
        int despawnCount = 0;
        InventoryState? sentInventory = null;
        uint sentInventorySlotMask = 0;
        ulong inventoryMask = SnapshotComponentId.Mask(SnapshotComponentId.Inventory);

        for (var index = 0; index < _records.Count; index++)
        {
            RecordCandidate record = _records[index];
            if (!_selected[index])
            {
                _deferredAliases.Add(record.Alias);
                if (!record.IsSpawn)
                {
                    // A deferred update leaves the alias stale beyond this snapshot's tick.
                    _pendingAliases.Add(record.Alias);
                }

                continue;
            }

            _encodedAliases.Add(record.Alias);
            if (record.Alias == observer.LocalPlayer
                && (record.Mask & inventoryMask) != 0
                && _zone.World.Components.TryGet<InventoryState>(out var inventories)
                && inventories.Has(record.Handle))
            {
                InventoryState current = inventories.Read(record.Handle);
                sentInventory = current;
                sentInventorySlotMask = !record.IsSpawn && ledger.AckedInventory is { } baselineInv
                    ? SnapshotComponentBodyCodec.InventoryDeltaSlotMask(baselineInv, current, ledger.UnackedInventorySlotMask())
                    : 0u;
            }

            if (record.IsSpawn)
            {
                EnsureSpawnCapacity(spawnCount + 1);
                _spawns[spawnCount++] = new EntitySpawnSnapshot(
                    record.Alias,
                    record.Key,
                    record.Kind,
                    record.Body);
                _spawnPairs.Add((record.Handle, record.Alias));
                _spawned.Add(record.Handle);
            }
            else
            {
                EnsureUpdateCapacity(updateCount + 1);
                _updates[updateCount++] = new EntityUpdateSnapshot(record.Alias, record.Mask, record.Body);
            }
        }

        _despawnAliases.Clear();
        for (var index = 0; index < _despawnPairs.Count; index++)
        {
            EnsureDespawnCapacity(despawnCount + 1);
            WireEntityId alias = _despawnPairs[index].Alias;
            _despawns[despawnCount++] = new EntityDespawnSnapshot(alias);
            _despawnAliases.Add(alias);
            _encodedAliases.Add(alias);
        }

        uint sequence = ledger.AllocateSequence();
        uint baseline = observer.LastAckedSnapshot;
        var header = new SnapshotHeader(
            (ulong)_zone.Tick.Value,
            sequence,
            baseline,
            LastProcessedMove(observer),
            _zone.Id,
            keyframe ? SnapshotFlags.Keyframe : SnapshotFlags.None,
            observer.Position.Map);

        _payload.ResetWrittenCount();

        try
        {
            SnapshotCodec.Write(
                _payload,
                header,
                _spawns.AsSpan(0, spawnCount),
                _updates.AsSpan(0, updateCount),
                _despawns.AsSpan(0, despawnCount),
                _options);
        }
        catch (ArgumentException exception)
        {
            return SnapshotDraft.Failed(
                new SnapshotBuildResult(
                    SnapshotBuildStatus.Invariant,
                    0,
                    baseline,
                    (ulong)_zone.Tick.Value,
                    0,
                    0,
                    0,
                    deferred,
                    bytesUsed,
                    ReadOnlyMemory<byte>.Empty,
                    new SnapshotError(SnapshotErrorCode.OversizeSnapshot, exception.Message),
                    _hint)
                {
                    Zone = _zone.Id,
                });
        }

        var result = new SnapshotBuildResult(
            keyframe ? SnapshotBuildStatus.Keyframe : SnapshotBuildStatus.Delta,
            sequence,
            baseline,
            (ulong)_zone.Tick.Value,
            spawnCount,
            updateCount,
            despawnCount,
            deferred,
            bytesUsed,
            _payload.WrittenMemory.ToArray(),
            default,
            _hint)
        {
            Zone = _zone.Id,
        };

        return new SnapshotDraft(
            result,
            sequence,
            _zone.Tick.Value,
            keyframe,
            reliableKeyframe,
            _spawnPairs.Count == 0 ? [] : _spawnPairs.ToArray(),
            _pendingAliases.Count == 0 ? [] : _pendingAliases.ToArray(),
            _despawnAliases.Count == 0 ? [] : _despawnAliases.ToArray(),
            _spawned.Count == 0 ? [] : _spawned.ToArray(),
            _encodedAliases.Count == 0 ? [] : _encodedAliases.ToArray(),
            _deferredAliases.Count == 0 ? [] : _deferredAliases.ToArray(),
            sentInventory,
            sentInventorySlotMask);
    }

    /// <summary>Gets the last move input the simulation processed for the observer's character.</summary>
    private uint LastProcessedMove(ObserverInterest observer)
    {
        var self = observer.LocalPlayerHandle;
        return !self.IsNone
            && _zone.World.Entities.IsAlive(self)
            && _zone.World.Components.TryGet<Movement>(out var movements)
            && movements.Has(self)
                ? movements.Read(self).Sequence
                : observer.LastAckedInput;
    }

    /// <summary>Advances the per-observer state of one successfully produced snapshot.</summary>
    /// <param name="observer">The observer the snapshot was built for.</param>
    /// <param name="ledger">The observer's ledger.</param>
    /// <param name="draft">The produced draft.</param>
    private void Commit(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        in SnapshotDraft draft)
    {
        ledger.Record(
            draft.Sequence,
            draft.Tick,
            draft.Keyframe,
            draft.Spawns,
            draft.Pending,
            draft.Despawns,
            draft.ReliableKeyframe,
            draft.SentInventory,
            draft.SentInventorySlotMask);
        ledger.UpdateWaiting(draft.Encoded, draft.Deferred);

        // The interest layer owns the pending-spawn queue; encoding the spawn is the only report that
        // removes it, and it must happen only once the payload exists.
        for (var index = 0; index < draft.Spawned.Length; index++)
        {
            observer.MarkSpawned(draft.Spawned[index]);
        }

        if (draft.Keyframe)
        {
            // ADR-057: the replication step owns the one-shot keyframe flag and clears it after sending.
            observer.ClearKeyframeRequirement();
        }
    }

    private bool TryAddSpawnRecord(
        WireEntityId alias,
        EntityHandle handle,
        EntityKey key,
        bool isOwner,
        out SnapshotError error)
    {
        ProjectionResult projection = _projection.ProjectSpawn(_zone, handle, isOwner);
        if (projection.Status == ProjectionStatus.Invariant)
        {
            error = projection.Error;
            return false;
        }

        error = default;
        if (projection.Status != ProjectionStatus.Encoded)
        {
            return true;
        }

        _records.Add(new RecordCandidate(
            alias,
            handle,
            key,
            projection.Kind,
            projection.Components,
            projection.Mask,
            IsSpawn: true,
            Cost: 7 + projection.Components.Length + 20));
        return true;
    }

    private void AddUpdateRecord(
        WireEntityId alias,
        EntityHandle handle,
        BitSet256 changed,
        bool isOwner,
        InventoryState? baselineInventory = null,
        uint forceInventorySlotMask = 0)
    {
        if (!_projection.TryClassify(_zone, handle, out EntityKind kind))
        {
            return;
        }

        ProjectionResult projection = _projection.ProjectUpdate(
            _zone,
            handle,
            kind,
            changed,
            isOwner,
            baselineInventory,
            forceInventorySlotMask);
        if (projection.Status != ProjectionStatus.Encoded)
        {
            return;
        }

        _records.Add(new RecordCandidate(
            alias,
            handle,
            default,
            kind,
            projection.Components,
            projection.Mask,
            IsSpawn: false,
            Cost: 14 + projection.Components.Length));
    }

    /// <summary>Applies the bandwidth budget and marks the selected records.</summary>
    private void SelectByBudget(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        int budgetBytes,
        out int deferred,
        out int bytesUsed)
    {
        deferred = 0;
        bytesUsed = 0;

        EnsureSelectionCapacity(_records.Count);
        _candidates.Clear();

        for (var index = 0; index < _records.Count; index++)
        {
            RecordCandidate record = _records[index];
            _selected[index] = false;
            _candidates.Add(new SnapshotCandidate(
                record.Alias,
                PriorityOf(observer, ledger, record),
                record.Cost,
                ledger.DeferredCount(record.Alias)));
        }

        if (_candidates.Count == 0)
        {
            return;
        }

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            CollectionsMarshal.AsSpan(_candidates),
            new SnapshotBandwidthPolicy(budgetBytes, budgetBytes));

        for (var index = 0; index < plan.Send.Count; index++)
        {
            int slot = IndexOf(plan.Send[index].Id);
            if (slot >= 0)
            {
                _selected[slot] = true;
            }
        }

        deferred = plan.Deferred.Count;
        bytesUsed = plan.BytesUsed;
    }

    /// <summary>Returns the record index of an alias, or -1 when it is absent.</summary>
    private int IndexOf(WireEntityId alias)
    {
        var low = 0;
        var high = _records.Count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            int order = _records[middle].Alias.CompareTo(alias);
            if (order == 0)
            {
                return middle;
            }

            if (order < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return -1;
    }

    /// <summary>Returns the replication priority of one record.</summary>
    /// <remarks>
    /// The base order is self, target, party, near, far. An entity whose updates were deferred raises its
    /// priority one step per deferred snapshot, capped at the target tier, so a starved entity eventually
    /// overtakes fresh lower-priority work without ever displacing the local player.
    /// </remarks>
    private SnapshotPriority PriorityOf(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        in RecordCandidate record)
    {
        if (record.Alias == observer.LocalPlayer)
        {
            return SnapshotPriority.LocalPlayer;
        }

        SnapshotPriority priority;
        if (IsObserverTarget(observer, record.Handle))
        {
            priority = SnapshotPriority.Target;
        }
        else if (observer.IsPartyMember(record.Handle))
        {
            priority = SnapshotPriority.Party;
        }
        else
        {
            priority = observer.DistanceChunks(record.Alias) <= 1
                ? SnapshotPriority.Nearby
                : SnapshotPriority.Normal;
        }

        int wait = Math.Min(
            ledger.DeferredCount(record.Alias),
            Math.Max(0, (int)priority - (int)SnapshotPriority.Target));
        return (SnapshotPriority)((int)priority - wait);
    }

    /// <summary>Returns whether an entity is the observer's own current attack or focus target.</summary>
    private bool IsObserverTarget(ObserverInterest observer, EntityHandle handle)
    {
        EntityHandle local = observer.LocalPlayerHandle;
        if (local.IsNone || handle.IsNone || !_zone.World.Entities.IsAlive(local))
        {
            return false;
        }

        if (_zone.World.Components.TryGet<Combat>(out var combats)
            && combats.Has(local)
            && combats.Read(local).Target == handle)
        {
            return true;
        }

        return _zone.World.Components.TryGet<NpcState>(out var npcs)
            && npcs.Has(local)
            && npcs.Read(local).Target == handle;
    }

    /// <summary>
    /// Replays the journal frames into one changed-component mask per visible alias, skipping changes the
    /// client already has for that alias.
    /// </summary>
    private void AccumulateChanges(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        ImmutableArray<ReplicationFrame> frames)
    {
        _changed.Clear();

        for (var frameIndex = 0; frameIndex < frames.Length; frameIndex++)
        {
            ReplicationFrame frame = frames[frameIndex];
            ImmutableArray<EntityChange> changes = frame.Changes;
            for (var index = 0; index < changes.Length; index++)
            {
                EntityChange change = changes[index];
                if (!_zone.World.Entities.IsAlive(change.Handle)
                    || !observer.Aliases.TryGetAlias(change.Handle, out WireEntityId alias))
                {
                    continue;
                }

                long freshness = ledger.FreshnessOf(alias);
                if (freshness >= frame.Tick.Value)
                {
                    continue;
                }

                ref BitSet256 mask = ref CollectionsMarshal.GetValueRefOrAddDefault(_changed, alias, out _);
                mask.UnionWith(change.ChangedComponents);
            }
        }
    }

    private SnapshotBuildResult Invariant(ObserverInterest observer, SnapshotError error)
    {
        return new SnapshotBuildResult(
            SnapshotBuildStatus.Invariant,
            0,
            observer.LastAckedSnapshot,
            (ulong)_zone.Tick.Value,
            0,
            0,
            0,
            0,
            0,
            ReadOnlyMemory<byte>.Empty,
            error,
            _hint)
        {
            Zone = _zone.Id,
        };
    }

    private SnapshotFlowHint ComputeHint(ObserverInterest observer)
    {
        int backlog = 0;
        if (_ledgers.TryGetValue(observer.Session, out var ledger))
        {
            backlog = ledger.Backlog;
        }

        bool slow = observer.IsSlowClient || backlog >= _flowPolicy.SlowClientBacklogSnapshots;
        int unaliased = observer.UnaliasedCount;
        bool aliasExhausted = unaliased > 0;
        bool reconnectRequired = aliasExhausted && observer.LocalPlayer.IsNone;

        return new SnapshotFlowHint(
            backlog,
            ReducedBudget: slow,
            SuggestedSlowClient: slow,
            _flowPolicy.SuggestRadius(observer.Policy.RadiusChunks, slow),
            unaliased,
            aliasExhausted,
            reconnectRequired,
            ledger?.QuarantinedCount ?? 0);
    }

    private ObserverReplicationLedger GetLedger(SessionId session)
    {
        if (_ledgers.TryGetValue(session, out var ledger))
        {
            return ledger;
        }

        ledger = new ObserverReplicationLedger();
        _ledgers.Add(session, ledger);
        return ledger;
    }

    private void ThrowIfForeignObserver(ObserverInterest observer)
    {
        if (observer.Zone != _zone.Id)
        {
            throw new ArgumentException(
                "The observer observes zone " + observer.Zone + ", not " + _zone.Id + ".",
                nameof(observer));
        }
    }

    private void ThrowIfTickOpen()
    {
        if (_zone.IsTickOpen)
        {
            throw new InvalidOperationException(
                "Snapshots are built after the tick's replication frame is committed; call ZoneState.EndTick first.");
        }
    }

    private void EnsureSelectionCapacity(int needed)
    {
        if (needed > _selected.Length)
        {
            _selected = new bool[Math.Max(needed, _selected.Length * 2)];
        }
    }

    private void EnsureSpawnCapacity(int needed)
    {
        if (needed > _spawns.Length)
        {
            Array.Resize(ref _spawns, Math.Max(needed, _spawns.Length * 2));
        }
    }

    private void EnsureUpdateCapacity(int needed)
    {
        if (needed > _updates.Length)
        {
            Array.Resize(ref _updates, Math.Max(needed, _updates.Length * 2));
        }
    }

    private void EnsureDespawnCapacity(int needed)
    {
        if (needed > _despawns.Length)
        {
            Array.Resize(ref _despawns, Math.Max(needed, _despawns.Length * 2));
        }
    }

    /// <summary>Orders despawn pairs by ascending alias so the despawn section is canonical.</summary>
    private sealed class AliasPairOrder : IComparer<(EntityHandle Handle, WireEntityId Alias)>
    {
        /// <summary>The shared comparer.</summary>
        public static AliasPairOrder Instance { get; } = new();

        /// <inheritdoc />
        public int Compare((EntityHandle Handle, WireEntityId Alias) x, (EntityHandle Handle, WireEntityId Alias) y) =>
            x.Alias.CompareTo(y.Alias);
    }

    /// <summary>One entity record before it becomes a wire record.</summary>
    /// <param name="Alias">Session-scoped alias.</param>
    /// <param name="Handle">Process-local entity handle.</param>
    /// <param name="Key">Durable entity key, used by a spawn record.</param>
    /// <param name="Kind">Wire entity kind.</param>
    /// <param name="Body">Encoded component set.</param>
    /// <param name="Mask">Changed-component mask of the encoded set.</param>
    /// <param name="IsSpawn">Whether the record spawns or updates.</param>
    /// <param name="Cost">Encoded bytes the record claims from the budget.</param>
    private readonly record struct RecordCandidate(
        WireEntityId Alias,
        EntityHandle Handle,
        EntityKey Key,
        EntityKind Kind,
        ReadOnlyMemory<byte> Body,
        ulong Mask,
        bool IsSpawn,
        int Cost);

    /// <summary>
    /// One encoded snapshot that has not advanced the per-observer state yet.
    /// </summary>
    /// <param name="Result">The result the caller receives.</param>
    /// <param name="Sequence">The snapshot sequence.</param>
    /// <param name="Tick">The simulation tick.</param>
    /// <param name="Keyframe">Whether the snapshot is a keyframe.</param>
    /// <param name="Spawns">The spawned handles and aliases.</param>
    /// <param name="ReliableKeyframe">Whether a keyframe was built for the reliable channel.</param>
    /// <param name="Pending">The aliases whose deferred change must keep an older freshness.</param>
    /// <param name="Despawns">The despawned aliases.</param>
    /// <param name="Spawned">The handles whose pending spawn is now reported.</param>
    /// <param name="Encoded">The aliases the snapshot carried or retired.</param>
    /// <param name="Deferred">The aliases the bandwidth budget postponed.</param>
    /// <param name="SentInventory">The owner's inventory state encoded in this snapshot, if any.</param>
    /// <param name="SentInventorySlotMask">Bitmask of inventory slots touched by this snapshot.</param>
    private readonly record struct SnapshotDraft(
        SnapshotBuildResult Result,
        uint Sequence,
        long Tick,
        bool Keyframe,
        bool ReliableKeyframe,
        (EntityHandle Handle, WireEntityId Alias)[] Spawns,
        WireEntityId[] Pending,
        WireEntityId[] Despawns,
        EntityHandle[] Spawned,
        WireEntityId[] Encoded,
        WireEntityId[] Deferred,
        InventoryState? SentInventory = null,
        uint SentInventorySlotMask = 0)
    {
        /// <summary>Gets the build status of the draft.</summary>
        public SnapshotBuildStatus Status => Result.Status;

        /// <summary>Creates a draft for a snapshot that must not advance the ledger.</summary>
        /// <param name="result">The invariant failure.</param>
        /// <returns>The failed draft.</returns>
        public static SnapshotDraft Failed(SnapshotBuildResult result) =>
            new(result, 0, 0, false, false, [], [], [], [], [], [], null, 0);
    }
}
