using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Presentation.Views;

/// <summary>
/// The client-side presentation replica: the decoded, renderable view of one zone.
/// </summary>
/// <remarks>
/// <para>
/// The replica is pure view state. It holds no ECS components, no simulation state, and no
/// authoritative claim: every value in it comes from a snapshot the server built, and every mutation
/// goes through <see cref="Apply"/>.
/// </para>
/// <para>
/// Entities are keyed by their session-scoped <see cref="WireEntityId"/> with a secondary index by
/// the durable <see cref="EntityKey"/>, so the UI can pin state to an entity across an alias change
/// without holding a wire alias.
/// </para>
/// <para>
/// <see cref="Apply"/> is atomic and follows the replication rules:
/// </para>
/// <list type="bullet">
/// <item><description>
/// A snapshot that is not newer than <see cref="LastSnapshotSequence"/> is superseded and mutates
/// nothing; a stale retransmit can never roll the replica back or leak an alias binding.
/// </description></item>
/// <item><description>
/// A keyframe resets the replica and replaces its live set with the keyframe's spawns.
/// </description></item>
/// <item><description>
/// Despawns are applied first, then spawns, then updates. The wire order inside a section is
/// preserved.
/// </description></item>
/// <item><description>
/// A spawn without a usable position is dropped whole: a spawn is all-or-nothing, so the replica
/// never creates a half-initialized entity. Dropping it is not a protocol violation, because the
/// missing component may simply be one this build does not understand.
/// </description></item>
/// <item><description>
/// An update or despawn for an alias the replica does not hold, or a spawn that rebinds a live alias,
/// is a protocol violation. The whole snapshot is dropped untouched and the replica asks for a
/// keyframe; it never crashes and never invents an entity.
/// </description></item>
/// </list>
/// <para>
/// The keyframe request itself is raised by the client runtime, which owns the transport and the
/// protocol baseline. The replica only classifies the failure as
/// <see cref="ReplicaApplyStatus.RequiresKeyframe"/>.
/// </para>
/// </remarks>
public sealed class ReplicaWorld
{
    private readonly Dictionary<uint, ReplicaEntity> _byWireId = new();
    private readonly Dictionary<EntityKey, ReplicaEntity> _byKey = new();

    /// <summary>The sequence of the last applied snapshot; zero means none.</summary>
    public uint LastSnapshotSequence { get; private set; }

    /// <summary>The last client command sequence the applied snapshots acknowledged.</summary>
    public uint LastAckedInputSequence { get; private set; }

    /// <summary>The number of entities in the replica.</summary>
    public int Count => _byWireId.Count;

    /// <summary>The entities in the replica, in unspecified order.</summary>
    /// <remarks>
    /// The collection is a live view of the replica and is invalidated by <see cref="Apply"/> and
    /// <see cref="Reset"/>. Never mutate it from a caller.
    /// </remarks>
    public IReadOnlyCollection<ReplicaEntity> Entities => _byWireId.Values;

    /// <summary>Looks an entity up by its session-scoped wire alias.</summary>
    /// <param name="id">The wire alias.</param>
    /// <param name="entity">The entity when the replica holds the alias.</param>
    /// <returns><see langword="true"/> when the alias is live in the replica.</returns>
    public bool TryGet(WireEntityId id, [NotNullWhen(true)] out ReplicaEntity? entity)
    {
        return _byWireId.TryGetValue(id.Value, out entity);
    }

    /// <summary>Looks an entity up by its durable identity.</summary>
    /// <param name="key">The durable entity key.</param>
    /// <param name="entity">The entity when the replica holds the key.</param>
    /// <returns><see langword="true"/> when the key is live in the replica.</returns>
    public bool TryGet(EntityKey key, [NotNullWhen(true)] out ReplicaEntity? entity)
    {
        return _byKey.TryGetValue(key, out entity);
    }

    /// <summary>Applies one snapshot to the replica.</summary>
    /// <param name="snapshot">The decoded snapshot to apply.</param>
    /// <returns>What happened to the snapshot and how many records were applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The method either applies the entire snapshot or mutates nothing; a partial application is
    /// never observable. Applying a snapshot with no records still advances the sequence and records
    /// the acknowledgement, because it is a valid heartbeat.
    /// </remarks>
    public ReplicaApplyResult Apply(ReplicaSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.Keyframe ? ApplyKeyframe(snapshot) : ApplyDelta(snapshot);
    }

    /// <summary>Drops every entity and forgets the applied sequence and acknowledgement.</summary>
    /// <remarks>
    /// Reset is for a reconnect or a zone change. It is never called by <see cref="Apply"/>: a
    /// keyframe resets the live set internally but keeps the sequence bookkeeping of the snapshot it
    /// carries.
    /// </remarks>
    public void Reset()
    {
        _byWireId.Clear();
        _byKey.Clear();
        LastSnapshotSequence = 0;
        LastAckedInputSequence = 0;
    }

    private ReplicaApplyResult ApplyDelta(ReplicaSnapshot snapshot)
    {
        if (snapshot.SnapshotSequence == 0
            || !IsNewer(snapshot.SnapshotSequence, LastSnapshotSequence))
        {
            return ReplicaApplyResult.SupersededResult(snapshot.SnapshotSequence);
        }

        if (!ValidateDelta(snapshot))
        {
            return ReplicaApplyResult.KeyframeRequired(snapshot.SnapshotSequence);
        }

        var despawned = 0;
        for (var index = 0; index < snapshot.Despawns.Count; index++)
        {
            if (Remove(snapshot.Despawns[index].Id))
            {
                despawned++;
            }
        }

        var spawned = 0;
        var dropped = 0;
        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            ReplicaSpawn spawn = snapshot.Spawns[index];
            if (spawn.Components.Position is null)
            {
                dropped++;
                continue;
            }

            Add(spawn, snapshot.ServerTick, snapshot.SnapshotSequence);
            spawned++;
        }

        var updated = 0;
        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            ReplicaUpdate update = snapshot.Updates[index];
            if (!_byWireId.TryGetValue(update.Id.Value, out ReplicaEntity? entity))
            {
                // Validated above; a concurrent mutation is a caller defect, not wire input.
                continue;
            }

            entity.ApplyUpdate(update.Components, snapshot.ServerTick, snapshot.SnapshotSequence);
            updated++;
        }

        LastSnapshotSequence = snapshot.SnapshotSequence;
        LastAckedInputSequence = MaxSequence(LastAckedInputSequence, snapshot.AckInputSequence);

        return new ReplicaApplyResult(
            ReplicaApplyStatus.Applied,
            snapshot.SnapshotSequence,
            spawned,
            updated,
            despawned,
            dropped);
    }

    private ReplicaApplyResult ApplyKeyframe(ReplicaSnapshot snapshot)
    {
        if (snapshot.SnapshotSequence == 0
            || (LastSnapshotSequence != 0 && !IsNewer(snapshot.SnapshotSequence, LastSnapshotSequence)))
        {
            return ReplicaApplyResult.SupersededResult(snapshot.SnapshotSequence);
        }

        // A keyframe's live set is exactly its spawn set. Update records would target aliases the
        // reset just unbound, so the keyframe is refused rather than applied with surprises.
        if (snapshot.Updates.Count != 0 || !ValidateSpawns(snapshot.Spawns))
        {
            return ReplicaApplyResult.KeyframeRequired(snapshot.SnapshotSequence);
        }

        _byWireId.Clear();
        _byKey.Clear();

        var spawned = 0;
        var dropped = 0;
        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            ReplicaSpawn spawn = snapshot.Spawns[index];
            if (spawn.Components.Position is null)
            {
                dropped++;
                continue;
            }

            Add(spawn, snapshot.ServerTick, snapshot.SnapshotSequence);
            spawned++;
        }

        LastSnapshotSequence = snapshot.SnapshotSequence;
        LastAckedInputSequence = snapshot.AckInputSequence;

        return new ReplicaApplyResult(
            ReplicaApplyStatus.Applied,
            snapshot.SnapshotSequence,
            spawned,
            0,
            0,
            dropped);
    }

    /// <summary>
    /// Validates a delta against the replica without mutating it.
    /// </summary>
    /// <param name="snapshot">The delta to validate.</param>
    /// <returns><see langword="true"/> when the snapshot can be applied atomically.</returns>
    private bool ValidateDelta(ReplicaSnapshot snapshot)
    {
        var despawned = new HashSet<uint>();
        for (var index = 0; index < snapshot.Despawns.Count; index++)
        {
            WireEntityId id = snapshot.Despawns[index].Id;
            if (id.IsNone || !despawned.Add(id.Value) || !_byWireId.ContainsKey(id.Value))
            {
                return false;
            }
        }

        var updated = new HashSet<uint>();
        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            WireEntityId id = snapshot.Updates[index].Id;
            if (id.IsNone || !updated.Add(id.Value) || !_byWireId.ContainsKey(id.Value))
            {
                return false;
            }
        }

        if (!ValidateSpawns(snapshot.Spawns))
        {
            return false;
        }

        // A delta may not rebind a live alias; the server must despawn it in an earlier snapshot.
        // The spawn and despawn sections are disjoint by protocol, so an alias being despawned in
        // this same snapshot cannot legitimately be respawned either.
        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            WireEntityId id = snapshot.Spawns[index].Id;
            if (_byWireId.ContainsKey(id.Value) || despawned.Contains(id.Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates the spawn section shape: identity, uniqueness, and order.</summary>
    /// <param name="spawns">The spawn records to validate.</param>
    /// <returns><see langword="true"/> when every record carries a usable identity.</returns>
    private static bool ValidateSpawns(IReadOnlyList<ReplicaSpawn> spawns)
    {
        var ids = new HashSet<uint>();
        var keys = new HashSet<EntityKey>();

        for (var index = 0; index < spawns.Count; index++)
        {
            ReplicaSpawn spawn = spawns[index];
            if (spawn.Id.IsNone || spawn.Key.IsEmpty || !ids.Add(spawn.Id.Value))
            {
                return false;
            }

            // Two aliases for one durable key in a single snapshot is ambiguous: the client cannot
            // tell which alias is the live one, and the key index would silently pick one.
            if (!keys.Add(spawn.Key))
            {
                return false;
            }
        }

        return true;
    }

    private void Add(ReplicaSpawn spawn, ulong serverTick, uint sequence)
    {
        // A keyframe or a server-side alias change can bind a durable key to a fresh alias while the
        // old alias is gone. The durable key is the identity the UI holds, so the old binding is
        // replaced instead of duplicated.
        if (_byKey.TryGetValue(spawn.Key, out ReplicaEntity? existing))
        {
            _byWireId.Remove(existing.WireId.Value);
            _byKey.Remove(spawn.Key);
        }

        var entity = new ReplicaEntity(spawn.Id, spawn.Key, spawn.Kind);
        entity.ApplySpawn(spawn.Components, serverTick, sequence);
        _byWireId[spawn.Id.Value] = entity;
        _byKey[spawn.Key] = entity;
    }

    private bool Remove(WireEntityId id)
    {
        if (!_byWireId.Remove(id.Value, out ReplicaEntity? entity))
        {
            return false;
        }

        _byKey.Remove(entity.Key);
        return true;
    }

    private static bool IsNewer(uint candidate, uint reference)
    {
        return unchecked((int)(candidate - reference)) > 0;
    }

    private static uint MaxSequence(uint current, uint candidate)
    {
        if (current == 0)
        {
            return candidate;
        }

        return IsNewer(candidate, current) ? candidate : current;
    }
}
