using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;

namespace CryBits.Client.Replication;

/// <summary>
/// Drives one decoded snapshot through the baseline, the alias table, and the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The order is part of the replication contract and is enforced here, in one place:
/// </para>
/// <list type="number">
/// <item><description>
/// The zone is checked first, before the baseline and the alias table, because a snapshot for another
/// zone shares no aliases and no sequence with this one. It is rejected without mutation and answered
/// with a zero keyframe request, so the caller always has an actionable recovery rather than a
/// <see cref="SnapshotApplyStatus.RequiresKeyframe"/> result with no request. The one exception is a
/// keyframe received from the snapshot channel: it is the server announcing that the character warped to
/// another zone, so the synchronizer resets every derived table and follows it. A keyframe response is
/// answered for the zone that requested it and never adopts a foreign zone, because a stale response for
/// the zone the client left can arrive after the new zone's snapshot.
/// </description></item>
/// <item><description>
/// <see cref="SnapshotBaselineTracker"/> accepts the snapshot. It is the only authority on whether a
/// snapshot is applicable, so a stale retransmit stops here.
/// </description></item>
/// <item><description>
/// <see cref="SnapshotAliasTable"/> commits the snapshot's alias bindings. It is committed only for an
/// accepted snapshot, so a superseded or rejected snapshot can never leak a binding or a rebind.
/// </description></item>
/// <item><description>
/// <see cref="ReplicaWorld"/> applies the presentation records.
/// </description></item>
/// </list>
/// <para>
/// Before either table is mutated the synchronizer validates the snapshot against both: a delta may not
/// reference an alias the server never announced, may not rebind a live alias, and may not move a live
/// durable key to a new alias without despawning the old one in the same snapshot.
/// </para>
/// <para>
/// Recovery has two distinct paths, and mixing them up causes a keyframe request loop:
/// </para>
/// <list type="bullet">
/// <item><description>
/// A baseline mismatch is recoverable by a delta. The request names the applied baseline, so
/// <see cref="KeyframePolicy"/> re-encodes against that baseline and the client can apply the answer.
/// When the baseline is zero the request names zero instead: the client has nothing to catch up from,
/// and a delta the server encodes against a sequence the client rolled back would be refused and
/// requested again, which is the keyframe request loop this rule closes.
/// </description></item>
/// <item><description>
/// A snapshot the client cannot trust — a decode failure, an unknown alias, a rebind — invalidates the
/// client's own derived state. The request then names sequence zero, which
/// <see cref="KeyframePolicy"/> always answers with a keyframe, and the baseline is rolled back to "no
/// baseline" so a delta encoded against the refused snapshot cannot be applied as if it had been. The
/// keyframe itself bypasses delta ordering, so it applies regardless of the rollback.
/// </description></item>
/// </list>
/// <para>
/// Nothing throws on wire input, and no path applies a snapshot partially.
/// </para>
/// </remarks>
public sealed class ReplicaSynchronizer
{
    private readonly SnapshotAliasTable _aliases;
    private readonly SnapshotBaselineTracker _baseline;
    private readonly ReplicaSnapshotMapper _mapper;

    private EntityKey _localPlayerKey;
    private ZoneId _zone;

    /// <summary>Creates a synchronizer.</summary>
    /// <param name="world">The replica to drive.</param>
    /// <param name="zone">The zone the snapshots describe.</param>
    /// <param name="components">
    /// The component body projection, or <see langword="null"/> for the default reader.
    /// </param>
    /// <param name="localPlayerKey">
    /// The durable key of the predicted entity, or <see cref="EntityKey.Empty"/> when this session does
    /// not predict one.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public ReplicaSynchronizer(
        ReplicaWorld world,
        ZoneId zone,
        IReplicaComponentReader? components = null,
        EntityKey localPlayerKey = default)
    {
        ArgumentNullException.ThrowIfNull(world);

        World = world;
        _zone = zone;
        _localPlayerKey = localPlayerKey;
        _aliases = new SnapshotAliasTable();
        _baseline = new SnapshotBaselineTracker();
        _mapper = new ReplicaSnapshotMapper(components);
    }

    /// <summary>The replica the synchronizer drives.</summary>
    public ReplicaWorld World { get; }

    /// <summary>The zone whose snapshots are accepted.</summary>
    public ZoneId Zone => _zone;

    /// <summary>The durable key of the predicted entity, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey LocalPlayerKey => _localPlayerKey;

    /// <summary>Sets the durable key of the predicted entity.</summary>
    /// <param name="key">The local player's key, or <see cref="EntityKey.Empty"/> to predict nothing.</param>
    /// <remarks>
    /// The character is chosen after the zone is known but before the first snapshot is applied, so the
    /// synchronizer accepts it at that point. Set it only while no snapshot stream is live; changing it
    /// mid-stream is a reconnect or zone change, which resets the synchronizer.
    /// </remarks>
    public void SetLocalPlayer(EntityKey key) => _localPlayerKey = key;

    /// <summary>The number of aliases currently bound.</summary>
    public int AliasCount => _aliases.Count;

    /// <summary>The last snapshot sequence the baseline accepted; zero means none.</summary>
    public uint BaselineSequence => _baseline.Baseline;

    /// <summary>Offers a decoded snapshot from the snapshot channel to the pipeline.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <param name="changes">The sink that receives entity-level changes, or <see langword="null"/>.</param>
    /// <returns>What the pipeline did with the snapshot.</returns>
    /// <remarks>
    /// A keyframe from the snapshot channel whose header names another zone is the server's warp
    /// announcement: every derived table is reset and the replica follows the new zone. A delta for
    /// another zone is rejected without mutation.
    /// </remarks>
    public SnapshotSyncResult Apply(in SnapshotReadResult snapshot, IReplicaChangeSink? changes = null) =>
        Apply(in snapshot, changes, allowZoneAdoption: true);

    /// <summary>Offers a decoded keyframe response to the pipeline.</summary>
    /// <param name="snapshot">The decoded keyframe payload.</param>
    /// <param name="changes">The sink that receives entity-level changes, or <see langword="null"/>.</param>
    /// <returns>What the pipeline did with the response.</returns>
    /// <remarks>
    /// A keyframe response is scoped to the zone that requested it, so it never adopts another zone. A
    /// stale response for the zone the client left is rejected as a zone mismatch and answered with a
    /// request for the zone the session observes now; switching back to the old zone would discard the
    /// new zone's snapshot and baseline.
    /// </remarks>
    public SnapshotSyncResult ApplyKeyframeResponse(
        in SnapshotReadResult snapshot,
        IReplicaChangeSink? changes = null) =>
        Apply(in snapshot, changes, allowZoneAdoption: false);

    /// <summary>Applies one decoded snapshot with an explicit zone-adoption rule.</summary>
    private SnapshotSyncResult Apply(
        in SnapshotReadResult snapshot,
        IReplicaChangeSink? changes,
        bool allowZoneAdoption)
    {
        if (!snapshot.Success)
        {
            _baseline.Reset();
            return ForceKeyframe(default);
        }

        SnapshotHeader header = snapshot.Header;
        if (allowZoneAdoption && header.Zone != _zone && (header.Flags & SnapshotFlags.Keyframe) != 0)
        {
            // A snapshot-channel keyframe of another zone means the character warped there.
            SetZone(header.Zone);
        }

        if (header.Zone != _zone)
        {
            // Checked before the baseline: a foreign-zone snapshot must not advance this zone's baseline
            // or bind an alias. The zero request keeps the result actionable; a host that has already
            // changed zone may discard it, but a caller that sends it always gets a keyframe.
            return RequestRecovery(header, forceKeyframe: true, TryGetLocalPlayer(), zoneMismatch: true);
        }

        SnapshotApplyResult baseline = _baseline.Apply(header);
        if (baseline.Superseded)
        {
            return new SnapshotSyncResult(
                SnapshotApplyStatus.Superseded,
                header.SnapshotSequence,
                header.ServerTick,
                header.AckInputSequence,
                (header.Flags & SnapshotFlags.Keyframe) != 0,
                ZoneMismatch: false,
                KeyframeRequest: null,
                TryGetLocalPlayer(),
                0,
                0,
                0,
                0,
                0);
        }

        if (baseline.RequiresKeyframe)
        {
            // A baseline mismatch is a delta problem, not a trust problem: ask for a delta encoded
            // against the applied baseline. The server answers with a keyframe only when its journal no
            // longer covers that baseline.
            return RequestRecovery(header, forceKeyframe: false, TryGetLocalPlayer());
        }

        if (!Validate(snapshot))
        {
            // The client cannot trust its own derived state, so only a keyframe can repair it. The
            // baseline rolls back because this snapshot was refused: a later delta encoded against it
            // would otherwise be applied as if the client had seen it.
            _baseline.Reset();
            return RequestRecovery(header, forceKeyframe: true, TryGetLocalPlayer());
        }

        ReplicaSnapshot mapped = _mapper.Map(snapshot);
        _aliases.Apply(snapshot);

        ReplicaApplyResult applied = World.Apply(mapped, changes);
        if (!applied.Applied)
        {
            // Unreachable after Validate: the replica applies exactly what was validated. If the two ever
            // disagree the only safe recovery is a full resync, so drop every derived table.
            _baseline.Reset();
            _aliases.Clear();
            World.Reset();
            return RequestRecovery(header, forceKeyframe: true, TryGetLocalPlayer());
        }

        World.CurrentMap = header.Map;

        return new SnapshotSyncResult(
            SnapshotApplyStatus.Applied,
            header.SnapshotSequence,
            header.ServerTick,
            header.AckInputSequence,
            (header.Flags & SnapshotFlags.Keyframe) != 0,
            ZoneMismatch: false,
            KeyframeRequest: null,
            TryGetLocalPlayer(),
            applied.Spawned,
            applied.Updated,
            applied.Despawned,
            applied.DroppedSpawns,
            applied.IgnoredUpdates);
    }

    /// <summary>Builds a keyframe request for a full resync of the current zone.</summary>
    /// <returns>The request to send on the control channel.</returns>
    /// <remarks>
    /// The request names sequence zero, which is always valid and always forces a keyframe. Use it after
    /// a reconnect, a zone entry, or any event that invalidated the replica.
    /// </remarks>
    public KeyframeRequestData CreateKeyframeRequest() => new(_zone, 0);

    /// <summary>Switches the zone, resetting every derived table.</summary>
    /// <param name="zone">The zone the session moved to.</param>
    /// <remarks>
    /// A zone transfer shares no aliases, no baseline, and no entities with the previous zone, so the
    /// switch is a full reset. Snapshots for the previous zone are rejected afterwards.
    /// </remarks>
    public void SetZone(ZoneId zone)
    {
        if (zone == _zone)
        {
            return;
        }

        _zone = zone;
        Reset();
    }

    /// <summary>Forgets the baseline, the alias table, and the replica.</summary>
    /// <remarks>
    /// Called on a reconnect and on a zone change, never mid-snapshot-stream.
    /// </remarks>
    public void Reset()
    {
        _baseline.Reset();
        _aliases.Clear();
        World.Reset();
    }

    /// <summary>Validates a snapshot against the alias table and the replica without mutating them.</summary>
    /// <param name="snapshot">The snapshot about to be committed.</param>
    /// <returns><see langword="true"/> when the snapshot can be applied atomically.</returns>
    private bool Validate(in SnapshotReadResult snapshot)
    {
        bool keyframe = (snapshot.Header.Flags & SnapshotFlags.Keyframe) != 0;

        // A keyframe's live set is exactly its spawn set; updates would target aliases it just unbound.
        // Its despawns are ignored, because they only describe aliases the server already forgot.
        if (keyframe)
        {
            return snapshot.Updates.Count == 0 && ValidateSpawns(snapshot.Spawns);
        }

        var seenIds = new HashSet<uint>(snapshot.Spawns.Count + snapshot.Updates.Count + snapshot.Despawns.Count);
        var freedKeys = new HashSet<EntityKey>(snapshot.Despawns.Count);

        for (var index = 0; index < snapshot.Despawns.Count; index++)
        {
            WireEntityId id = snapshot.Despawns[index].Id;
            if (id.IsNone || !seenIds.Add(id.Value))
            {
                return false;
            }

            // Unknown when an earlier delta already removed it and the server has not heard yet.
            if (_aliases.TryGet(id, out EntityKey key))
            {
                freedKeys.Add(key);
            }
        }

        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            WireEntityId id = snapshot.Updates[index].Id;

            // The alias table is the authority on liveness, not the replica: an alias the client knows
            // but cannot render must keep accepting updates instead of triggering a keyframe storm.
            if (id.IsNone || !seenIds.Add(id.Value) || !_aliases.TryGet(id, out _))
            {
                return false;
            }
        }

        if (!ValidateSpawns(snapshot.Spawns))
        {
            return false;
        }

        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            EntitySpawnSnapshot spawn = snapshot.Spawns[index];

            // A delta repeats a spawn until it is acknowledged, but may not rebind a live alias.
            if (_aliases.TryGet(spawn.Id, out EntityKey bound))
            {
                if (bound != spawn.Key)
                {
                    return false;
                }

                continue;
            }

            // A durable key may only move to a new alias when this snapshot despawns the old one;
            // otherwise the client cannot tell which alias is authoritative.
            if (World.TryGet(spawn.Key, out _) && !freedKeys.Contains(spawn.Key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates the spawn section shape: identity and uniqueness.</summary>
    /// <param name="spawns">The spawn records to validate.</param>
    /// <returns><see langword="true"/> when every record carries a usable identity.</returns>
    private static bool ValidateSpawns(IReadOnlyList<EntitySpawnSnapshot> spawns)
    {
        var ids = new HashSet<uint>(spawns.Count);
        var keys = new HashSet<EntityKey>(spawns.Count);

        for (var index = 0; index < spawns.Count; index++)
        {
            EntitySpawnSnapshot spawn = spawns[index];
            if (spawn.Id.IsNone || spawn.Key.IsEmpty || !ids.Add(spawn.Id.Value) || !keys.Add(spawn.Key))
            {
                return false;
            }
        }

        return true;
    }

    private SnapshotSyncResult RequestRecovery(
        in SnapshotHeader header,
        bool forceKeyframe,
        LocalPlayerPlacement? localPlayer,
        bool zoneMismatch = false)
    {
        // Sequence zero is the explicit full-resync request: KeyframePolicy always answers it with a
        // keyframe, so a client that invalidated its own state can never be answered with a delta it
        // would refuse again. A zero baseline means exactly that, even when the caller did not force a
        // keyframe: the last applied world sequence is not a baseline the server may encode against.
        uint requested = forceKeyframe || !_baseline.HasBaseline ? 0u : _baseline.Baseline;
        var request = new KeyframeRequestData(_zone, requested);

        return new SnapshotSyncResult(
            SnapshotApplyStatus.RequiresKeyframe,
            header.SnapshotSequence,
            header.ServerTick,
            header.AckInputSequence,
            (header.Flags & SnapshotFlags.Keyframe) != 0,
            zoneMismatch,
            request,
            localPlayer,
            0,
            0,
            0,
            0,
            0);
    }

    private SnapshotSyncResult ForceKeyframe(in SnapshotHeader header)
    {
        return RequestRecovery(header, forceKeyframe: true, TryGetLocalPlayer());
    }

    private LocalPlayerPlacement? TryGetLocalPlayer()
    {
        if (_localPlayerKey.IsEmpty)
        {
            return null;
        }

        return World.TryGet(_localPlayerKey, out ReplicaEntity? entity)
            ? new LocalPlayerPlacement(entity.Position, entity.Movement)
            : null;
    }
}
