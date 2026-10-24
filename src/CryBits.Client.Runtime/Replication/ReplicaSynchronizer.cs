using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.Protocol.Snapshots;

namespace CryBits.Client.Runtime.Replication;

/// <summary>
/// Drives one decoded snapshot through the baseline, the alias table, and the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The order is part of the replication contract and is enforced here, in one place:
/// </para>
/// <list type="number">
/// <item><description>
/// <see cref="SnapshotBaselineTracker"/> accepts the snapshot. It is the only authority on whether a
/// snapshot is applicable, so a stale retransmit stops here.
/// </description></item>
/// <item><description>
/// <see cref="SnapshotAliasTable"/> commits the snapshot's alias bindings. It is committed only for
/// an accepted snapshot, so a superseded or rejected snapshot can never leak a binding or a rebind.
/// </description></item>
/// <item><description>
/// <see cref="ReplicaWorld"/> applies the presentation records.
/// </description></item>
/// </list>
/// <para>
/// Before either table is mutated the synchronizer validates the snapshot against both: every update
/// and despawn must name a live alias, and no spawn may rebind a live alias. A failure is a protocol
/// violation, not a render hiccup: the snapshot is dropped whole, the baseline is reset, and a
/// <see cref="KeyframeRequest"/> is raised so the server can resend a full zone. Nothing is ever
/// half-applied and nothing throws on wire input.
/// </para>
/// <para>
/// A decode failure is treated the same way as an alias violation, because the usual cause is a
/// client whose alias table no longer matches the server's, and a keyframe is the only recovery.
/// </para>
/// </remarks>
public sealed class ReplicaSynchronizer
{
    private readonly ZoneId _zone;
    private readonly SnapshotAliasTable _aliases;
    private readonly SnapshotBaselineTracker _baseline;
    private readonly ReplicaSnapshotMapper _mapper;

    /// <summary>Creates a synchronizer.</summary>
    /// <param name="world">The replica to drive.</param>
    /// <param name="zone">The zone the snapshots describe.</param>
    /// <param name="components">
    /// The component body projection, or <see langword="null"/> for the default reader.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public ReplicaSynchronizer(
        ReplicaWorld world,
        ZoneId zone,
        IReplicaComponentReader? components = null)
    {
        ArgumentNullException.ThrowIfNull(world);

        World = world;
        _zone = zone;
        _aliases = new SnapshotAliasTable();
        _baseline = new SnapshotBaselineTracker();
        _mapper = new ReplicaSnapshotMapper(components);
    }

    /// <summary>The replica the synchronizer drives.</summary>
    public ReplicaWorld World { get; }

    /// <summary>The number of aliases currently bound.</summary>
    public int AliasCount => _aliases.Count;

    /// <summary>The last snapshot sequence the baseline accepted; zero means none.</summary>
    public uint BaselineSequence => _baseline.Baseline;

    /// <summary>Offers a decoded snapshot to the pipeline.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <returns>What the pipeline did with the snapshot.</returns>
    public SnapshotSyncResult Apply(in SnapshotReadResult snapshot)
    {
        if (!snapshot.Success)
        {
            return RequestKeyframe(snapshot.Header.SnapshotSequence);
        }

        SnapshotApplyResult baseline = _baseline.Apply(snapshot.Header);
        if (baseline.Superseded)
        {
            return new SnapshotSyncResult(
                SnapshotApplyStatus.Superseded,
                snapshot.Header.SnapshotSequence,
                null,
                0,
                0,
                0,
                0);
        }

        if (baseline.RequiresKeyframe)
        {
            return RequestKeyframe(snapshot.Header.SnapshotSequence);
        }

        if (!Validate(snapshot))
        {
            // A protocol violation invalidates the delta chain, so the baseline must not keep
            // advancing from a snapshot the client refuses to apply.
            _baseline.Reset();
            return RequestKeyframe(snapshot.Header.SnapshotSequence);
        }

        ReplicaSnapshot mapped = _mapper.Map(snapshot);

        _aliases.Apply(snapshot);

        ReplicaApplyResult applied = World.Apply(mapped);
        if (!applied.Applied)
        {
            // Unreachable after Validate: the replica applies exactly what was validated. If the two
            // ever disagree the only safe recovery is a full resync, so drop every derived table.
            _baseline.Reset();
            _aliases.Clear();
            World.Reset();
            return RequestKeyframe(snapshot.Header.SnapshotSequence);
        }

        return new SnapshotSyncResult(
            SnapshotApplyStatus.Applied,
            snapshot.Header.SnapshotSequence,
            null,
            applied.Spawned,
            applied.Updated,
            applied.Despawned,
            applied.DroppedSpawns);
    }

    /// <summary>Builds a keyframe request for the current replica state.</summary>
    /// <returns>The request to send on the control channel.</returns>
    public KeyframeRequest CreateKeyframeRequest() => new(_zone, World.LastSnapshotSequence);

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

        // A keyframe's live set is exactly its spawn set; updates would target aliases it just
        // unbound.
        if (keyframe && snapshot.Updates.Count != 0)
        {
            return false;
        }

        var seenIds = new HashSet<uint>(snapshot.Spawns.Count + snapshot.Updates.Count + snapshot.Despawns.Count);
        var seenKeys = new HashSet<EntityKey>(snapshot.Spawns.Count);

        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            EntitySpawnSnapshot spawn = snapshot.Spawns[index];
            if (spawn.Id.IsNone || spawn.Key.IsEmpty || !seenIds.Add(spawn.Id.Value) || !seenKeys.Add(spawn.Key))
            {
                return false;
            }

            // A delta may not rebind a live alias; the server must despawn it in an earlier snapshot.
            // A keyframe is authoritative and replaces every binding.
            if (!keyframe && (_aliases.TryGet(spawn.Id, out EntityKey existing) && existing != spawn.Key))
            {
                return false;
            }

            if (!keyframe && World.TryGet(spawn.Id, out _))
            {
                return false;
            }
        }

        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            WireEntityId id = snapshot.Updates[index].Id;
            if (id.IsNone || !seenIds.Add(id.Value) || !IsLiveAlias(id))
            {
                return false;
            }
        }

        for (var index = 0; index < snapshot.Despawns.Count; index++)
        {
            WireEntityId id = snapshot.Despawns[index].Id;
            if (id.IsNone || !seenIds.Add(id.Value) || !IsLiveAlias(id))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether an alias is bound in both the alias table and the replica.</summary>
    /// <param name="id">The wire alias.</param>
    /// <returns><see langword="true"/> when both indexes agree the alias is live.</returns>
    private bool IsLiveAlias(WireEntityId id) => _aliases.TryGet(id, out _) && World.TryGet(id, out _);

    private SnapshotSyncResult RequestKeyframe(uint sequence)
    {
        return new SnapshotSyncResult(
            SnapshotApplyStatus.RequiresKeyframe,
            sequence,
            CreateKeyframeRequest(),
            0,
            0,
            0,
            0);
    }
}
