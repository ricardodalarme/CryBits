using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Commands;
using CryBits.Protocol.Errors;
using CryBits.Protocol.Messages;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Interest;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using KeyframeRequestMessage = CryBits.Protocol.Messages.KeyframeRequest;
using KeyframeResponseMessage = CryBits.Protocol.Messages.KeyframeResponse;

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
/// missing required component is an invariant failure for the whole snapshot, never a partial entity.
/// </para>
/// <para>
/// <b>Updates.</b> An update carries only the components that changed in the replayed frames and are
/// replicated for the entity's kind. The mask is derived from the encoded entries.
/// </para>
/// <para>
/// <b>Despawns.</b> A despawn is emitted only for an alias the client provably holds, and only once the
/// alias has left the interest set. Despawns are always sent, because a starved despawn leaves a ghost
/// entity the client can never remove.
/// </para>
/// <para>
/// <b>Order.</b> Records are encoded in ascending alias order, so identical world and tick input produce
/// identical bytes. The bandwidth planner decides which entities fit the budget; the encoded order is
/// canonical regardless of the planner's priority order.
/// </para>
/// <para>
/// <b>Delivery.</b> One payload is one complete snapshot (ADR-039a). The builder never fragments, and a
/// payload that would exceed the configured limit is a structured failure instead.
/// </para>
/// </remarks>
public sealed class SnapshotBuilder
{
    private const int RecordScratch = 64;
    private const int HeaderReserve = 64;

    private readonly ZoneState _zone;
    private readonly SnapshotProjection _projection;
    private readonly SnapshotCodecOptions _options;
    private readonly SnapshotClientFlowPolicy _flowPolicy;
    private readonly Dictionary<SessionId, ObserverReplicationLedger> _ledgers = [];
    private readonly Dictionary<WireEntityId, BitSet256> _changed = [];
    private readonly List<RecordCandidate> _records = [];
    private readonly List<SnapshotCandidate> _candidates = [];
    private readonly List<(EntityHandle Handle, WireEntityId Alias)> _spawnPairs = [];
    private readonly List<(EntityHandle Handle, WireEntityId Alias)> _despawnPairs = [];
    private readonly List<WireEntityId> _updateAliases = [];
    private readonly List<WireEntityId> _despawnAliases = [];
    private readonly List<WireEntityId> _pendingAliases = [];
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
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public SnapshotBuilder(
        ZoneState zone,
        SnapshotProjection? projection = null,
        SnapshotCodecOptions? codecOptions = null,
        SnapshotClientFlowPolicy? flowPolicy = null)
    {
        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
        _projection = projection ?? new SnapshotProjection();
        _options = codecOptions ?? SnapshotCodecOptions.Default;
        _flowPolicy = flowPolicy ?? SnapshotClientFlowPolicy.Default;
        _flowPolicy.Validate();
    }

    /// <summary>The zone this builder replicates.</summary>
    public ZoneId Zone => _zone.Id;

    /// <summary>The component projection this builder encodes with.</summary>
    public SnapshotProjection Projection => _projection;

    /// <summary>The codec limits this builder encodes with.</summary>
    public SnapshotCodecOptions CodecOptions => _options;

    /// <summary>The client-flow policy this builder applies.</summary>
    public SnapshotClientFlowPolicy FlowPolicy => _flowPolicy;

    /// <summary>The number of observers with replication state.</summary>
    public int ObserverCount => _ledgers.Count;

    /// <summary>
    /// Builds the next snapshot for one observer.
    /// </summary>
    /// <param name="observer">The observer to build for; it must be registered in this builder's zone.</param>
    /// <returns>The encoded snapshot, a skip decision, or a structured invariant failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The observer does not observe this builder's zone.</exception>
    /// <exception cref="InvalidOperationException">The zone has an open tick; call after the tick's frame is committed.</exception>
    public SnapshotBuildResult Build(ObserverInterest observer) => BuildCore(observer, forceKeyframe: false);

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
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The observer does not observe this builder's zone.</exception>
    public KeyframeResponseResult BuildKeyframeResponse(ObserverInterest observer, ReadOnlySpan<byte> requestPayload)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ThrowIfForeignObserver(observer);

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

        SnapshotBuildResult build = BuildCore(observer, forceKeyframe: true);
        if (build.Status == SnapshotBuildStatus.Invariant)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.Invariant,
                build.Error.ToString(),
                build.Error);
        }

        if (build.Payload.Length > KeyframeCodec.MaxKeyframeBytes)
        {
            return KeyframeResponseResult.Fail(
                KeyframeResponseErrorCode.OversizeKeyframe,
                "The keyframe needs " + build.Payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the "
                    + KeyframeCodec.MaxKeyframeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "-byte reliable limit.");
        }

        var response = new KeyframeResponseMessage(request.ZoneId, build.SnapshotSequence, build.Payload);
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

        return new KeyframeResponseResult(
            true,
            build.SnapshotSequence,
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

    private SnapshotBuildResult BuildCore(ObserverInterest observer, bool forceKeyframe)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ThrowIfForeignObserver(observer);

        if (_zone.IsTickOpen)
        {
            throw new InvalidOperationException(
                "Snapshots are built after the tick's replication frame is committed; call ZoneState.EndTick first.");
        }

        ObserverReplicationLedger ledger = GetLedger(observer.Session);
        bool keyframe = ledger.Reconcile(observer) || forceKeyframe;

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

        int backlog = ledger.Backlog;
        bool slow = observer.IsSlowClient || backlog >= _flowPolicy.SlowClientBacklogSnapshots;
        var hint = new SnapshotFlowHint(
            backlog,
            slow,
            slow,
            _flowPolicy.SuggestRadius(observer.Policy.RadiusChunks, slow),
            observer.UnaliasedCount);

        if (!keyframe && slow && _zone.Tick.Value % _flowPolicy.SlowClientIntervalTicks != 0)
        {
            return new SnapshotBuildResult(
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
                hint);
        }

        return keyframe
            ? BuildKeyframeCore(observer, ledger, hint)
            : BuildDeltaCore(observer, ledger, frames, hint);
    }

    private SnapshotBuildResult BuildDeltaCore(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        ImmutableArray<ReplicationFrame> frames,
        SnapshotFlowHint hint)
    {
        AccumulateChanges(observer, ledger, frames);

        _records.Clear();
        _spawnPairs.Clear();
        _despawnPairs.Clear();
        _updateAliases.Clear();
        _pendingAliases.Clear();

        foreach (WireEntityId alias in observer.AssignedAliases)
        {
            if (!observer.Aliases.TryResolve(alias, out EntityHandle handle, out EntityKey key))
            {
                continue;
            }

            bool isOwner = alias == observer.LocalPlayer;

            if (!ledger.KnownBinding.ContainsKey(alias))
            {
                if (!TryAddSpawnRecord(alias, handle, key, isOwner, out SnapshotError error))
                {
                    return Invariant(observer, ledger, error, hint);
                }

                continue;
            }

            if (_changed.TryGetValue(alias, out BitSet256 changed))
            {
                if (!TryAddUpdateRecord(alias, handle, changed, isOwner, out SnapshotError error))
                {
                    return Invariant(observer, ledger, error, hint);
                }
            }
        }

        // The known set is the client's acknowledged live set. An alias that no longer resolves to the
        // same handle left the interest set, was destroyed, or was retired and reissued to another entity.
        foreach (var pair in ledger.KnownBinding)
        {
            if (observer.Aliases.TryResolve(pair.Key, out EntityHandle resolved) && resolved == pair.Value)
            {
                continue;
            }

            _despawnPairs.Add((pair.Value, pair.Key));
        }

        _despawnPairs.Sort(AliasPairOrder.Instance);

        return Encode(observer, ledger, keyframe: false);
    }

    private SnapshotBuildResult BuildKeyframeCore(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        SnapshotFlowHint hint)
    {
        _records.Clear();
        _spawnPairs.Clear();
        _despawnPairs.Clear();
        _updateAliases.Clear();
        _pendingAliases.Clear();

        foreach (WireEntityId alias in observer.AssignedAliases)
        {
            if (!observer.Aliases.TryResolve(alias, out EntityHandle handle, out EntityKey key))
            {
                continue;
            }

            if (!TryAddSpawnRecord(alias, handle, key, isOwner: alias == observer.LocalPlayer, out SnapshotError error))
            {
                return Invariant(observer, ledger, error, hint);
            }
        }

        SnapshotBuildResult result = Encode(observer, ledger, keyframe: true);
        if (result.Status == SnapshotBuildStatus.Keyframe)
        {
            // ADR-057: the replication step owns the one-shot keyframe flag and clears it after sending.
            observer.ClearKeyframeRequirement();
        }

        return result;
    }

    private SnapshotBuildResult Encode(ObserverInterest observer, ObserverReplicationLedger ledger, bool keyframe)
    {
        int budgetBytes = Math.Min(
            observer.EffectiveBudgetBytes,
            Math.Max(0, _options.MaxSnapshotBytes - HeaderReserve));

        SelectByBudget(observer, budgetBytes, out int deferred, out int bytesUsed);

        int spawnCount = 0;
        int updateCount = 0;
        int despawnCount = 0;

        for (var index = 0; index < _records.Count; index++)
        {
            RecordCandidate record = _records[index];
            if (!_selected[index])
            {
                if (!record.IsSpawn)
                {
                    // A deferred update leaves the alias stale beyond this snapshot's tick.
                    _pendingAliases.Add(record.Alias);
                }

                continue;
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

                // The interest layer owns the pending-spawn queue; encoding the spawn is the only
                // report that removes it.
                observer.MarkSpawned(record.Handle);
            }
            else
            {
                EnsureUpdateCapacity(updateCount + 1);
                _updates[updateCount++] = new EntityUpdateSnapshot(record.Alias, record.Mask, record.Body);
                _updateAliases.Add(record.Alias);
            }
        }

        _despawnAliases.Clear();
        for (var index = 0; index < _despawnPairs.Count; index++)
        {
            EnsureDespawnCapacity(despawnCount + 1);
            WireEntityId alias = _despawnPairs[index].Alias;
            _despawns[despawnCount++] = new EntityDespawnSnapshot(alias);
            _despawnAliases.Add(alias);
        }

        uint sequence = ledger.AllocateSequence();
        uint baseline = observer.LastAckedSnapshot;
        var header = new SnapshotHeader(
            (ulong)_zone.Tick.Value,
            sequence,
            baseline,
            observer.LastAckedInput,
            _zone.Id,
            keyframe ? SnapshotFlags.Keyframe : SnapshotFlags.None);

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
            return new SnapshotBuildResult(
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
                ComputeHint(observer));
        }

        ledger.Record(
            sequence,
            _zone.Tick.Value,
            keyframe,
            _spawnPairs.Count == 0 ? [] : _spawnPairs.ToArray(),
            _updateAliases.Count == 0 ? [] : _updateAliases.ToArray(),
            _pendingAliases.Count == 0 ? [] : _pendingAliases.ToArray(),
            _despawnAliases.Count == 0 ? [] : _despawnAliases.ToArray());

        return new SnapshotBuildResult(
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
            ComputeHint(observer));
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

    private bool TryAddUpdateRecord(
        WireEntityId alias,
        EntityHandle handle,
        BitSet256 changed,
        bool isOwner,
        out SnapshotError error)
    {
        error = default;

        if (!_projection.TryClassify(_zone, handle, out EntityKind kind))
        {
            return true;
        }

        ProjectionResult projection = _projection.ProjectUpdate(_zone, handle, kind, changed, isOwner);
        if (projection.Status == ProjectionStatus.Invariant)
        {
            error = projection.Error;
            return false;
        }

        if (projection.Status != ProjectionStatus.Encoded)
        {
            return true;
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
        return true;
    }

    /// <summary>Applies the bandwidth budget and marks the selected records.</summary>
    private void SelectByBudget(ObserverInterest observer, int budgetBytes, out int deferred, out int bytesUsed)
    {
        deferred = 0;
        bytesUsed = 0;

        EnsureSelectionCapacity(_records.Count);
        _candidates.Clear();

        for (var index = 0; index < _records.Count; index++)
        {
            RecordCandidate record = _records[index];
            _selected[index] = false;
            _candidates.Add(new SnapshotCandidate(record.Alias, PriorityOf(observer, record), record.Cost));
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
    private static SnapshotPriority PriorityOf(ObserverInterest observer, in RecordCandidate record)
    {
        if (record.Alias == observer.LocalPlayer)
        {
            return SnapshotPriority.LocalPlayer;
        }

        if (observer.IsPartyMember(record.Handle))
        {
            return SnapshotPriority.Party;
        }

        return observer.DistanceChunks(record.Alias) <= 1
            ? SnapshotPriority.Nearby
            : SnapshotPriority.Normal;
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

    private SnapshotBuildResult Invariant(
        ObserverInterest observer,
        ObserverReplicationLedger ledger,
        SnapshotError error,
        SnapshotFlowHint hint)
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
            hint);
    }

    private SnapshotFlowHint ComputeHint(ObserverInterest observer)
    {
        int backlog = 0;
        if (_ledgers.TryGetValue(observer.Session, out var ledger))
        {
            backlog = ledger.Backlog;
        }

        bool slow = observer.IsSlowClient || backlog >= _flowPolicy.SlowClientBacklogSnapshots;
        return new SnapshotFlowHint(
            backlog,
            slow,
            slow,
            _flowPolicy.SuggestRadius(observer.Policy.RadiusChunks, slow),
            observer.UnaliasedCount);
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
}
