using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Rendering.Views;

/// <summary>
/// Receives the entity-level changes one applied snapshot produced.
/// </summary>
/// <remarks>
/// <para>
/// The sink is how the client runtime turns replica changes into the immutable UI/audio event stream
/// without diffing the whole replica every frame. It is called synchronously while the snapshot is
/// applied, in apply order: despawns, then spawns, then updates.
/// </para>
/// <para>
/// Implementations must not mutate the replica or the entity they are handed. They may read the entity
/// as it is at the moment of the call, which for an update is its post-update state.
/// </para>
/// </remarks>
public interface IReplicaChangeSink
{
    /// <summary>Called when a keyframe replaced a non-empty live set.</summary>
    /// <remarks>
    /// Called once, after the previous live set was cleared and before the keyframe's spawns are added.
    /// The UI must discard every per-entity cache it built from the previous set; by the time it drains
    /// the resulting events the replica already holds the new set, so it rebuilds from the replica rather
    /// than from the stale cache. A keyframe that replaces nothing does not call it.
    /// </remarks>
    void OnReplicaReset();

    /// <summary>Called after an entity was created or re-identified.</summary>
    /// <param name="entity">The entity, already carrying its spawn components.</param>
    void OnEntitySpawned(ReplicaEntity entity);

    /// <summary>Called after an entity's components were updated.</summary>
    /// <param name="entity">The entity, already carrying its updated components.</param>
    /// <param name="previousPosition">The placement before the update.</param>
    /// <param name="positionChanged">Whether the tile or the world position changed.</param>
    /// <param name="died">Whether the update took the entity from a live health pool to a dead one.</param>
    void OnEntityUpdated(
        ReplicaEntity entity,
        in PositionView previousPosition,
        bool positionChanged,
        bool died);

    /// <summary>Called after an entity left the replica.</summary>
    /// <param name="entity">The entity as it was when it left.</param>
    void OnEntityDespawned(ReplicaEntity entity);
}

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
/// without holding a wire alias. An alias the server announced but the client could not materialize, for
/// example because a component body is newer than this build understands, stays <em>known</em>: updates
/// and despawns for it are tolerated instead of forcing a resynchronization the server cannot improve on.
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
/// A keyframe resets the live set and replaces it with the keyframe's spawns. Its despawn records are
/// ignored: the live set is exactly the spawn set, so a despawn for an alias the client no longer holds
/// is not a protocol violation. When it replaced a non-empty set the change sink is told before the new
/// spawns, so the UI can discard the old set instead of keeping ghosts of entities the keyframe dropped.
/// </description></item>
/// <item><description>
/// Despawns are applied first, then spawns, then updates. The wire order inside a section is
/// preserved, and a spawn may claim a durable key whose previous alias this same snapshot despawned.
/// </description></item>
/// <item><description>
/// A spawn without a usable position is dropped whole: a spawn is all-or-nothing, so the replica
/// never creates a half-initialized entity. Its alias is still remembered as known, because the server
/// has bound it and will keep addressing it.
/// </description></item>
/// <item><description>
/// An update or despawn for an alias the server never announced, or a spawn that rebinds a live alias,
/// is a protocol violation. The whole snapshot is dropped untouched and the replica asks for a
/// keyframe; it never crashes and never invents an entity.
/// </description></item>
/// <item><description>
/// A spawn that re-identifies a live durable key under a new alias, without that alias being despawned
/// in the same snapshot, is rejected: the client cannot know which alias is authoritative.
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
    private readonly Dictionary<EntityKey, ReplicaEntity> _reusable = new();
    private readonly HashSet<uint> _knownAliases = [];

    /// <summary>The sequence of the last applied snapshot; zero means none.</summary>
    public uint LastSnapshotSequence { get; private set; }

    /// <summary>The authoritative server tick of the last applied snapshot; zero means none.</summary>
    public ulong LastServerTick { get; private set; }

    /// <summary>The last client command sequence the applied snapshots acknowledged.</summary>
    public uint LastAckedInputSequence { get; private set; }

    /// <summary>The map the local player stands on, or an empty identity before the first snapshot.</summary>
    public MapId CurrentMap { get; set; }

    /// <summary>The number of renderable entities in the replica.</summary>
    public int Count => _byWireId.Count;

    /// <summary>The number of aliases the server has announced, renderable or not.</summary>
    public int KnownAliasCount => _knownAliases.Count;

    /// <summary>The entities in the replica, in unspecified order.</summary>
    /// <remarks>
    /// The collection is a live view of the replica and is invalidated by <see cref="Apply"/> and
    /// <see cref="Reset"/>. Never mutate it from a caller.
    /// </remarks>
    public IReadOnlyCollection<ReplicaEntity> Entities => _byWireId.Values;

    /// <summary>Looks an entity up by its session-scoped wire alias.</summary>
    /// <param name="id">The wire alias.</param>
    /// <param name="entity">The entity when the replica holds the alias.</param>
    /// <returns><see langword="true"/> when the alias is live and renderable in the replica.</returns>
    public bool TryGet(WireEntityId id, [NotNullWhen(true)] out ReplicaEntity? entity)
    {
        return _byWireId.TryGetValue(id.Value, out entity);
    }

    /// <summary>Looks an entity up by its durable identity.</summary>
    /// <param name="key">The durable entity key.</param>
    /// <param name="entity">The entity when the replica holds the key.</param>
    /// <returns><see langword="true"/> when the key is renderable in the replica.</returns>
    public bool TryGet(EntityKey key, [NotNullWhen(true)] out ReplicaEntity? entity)
    {
        return _byKey.TryGetValue(key, out entity);
    }

    /// <summary>Returns whether the server has announced an alias, whether or not it is renderable.</summary>
    /// <param name="id">The wire alias.</param>
    /// <returns><see langword="true"/> when the alias is live in the server's view.</returns>
    public bool IsKnownAlias(WireEntityId id) => _knownAliases.Contains(id.Value);

    /// <summary>Applies one snapshot to the replica.</summary>
    /// <param name="snapshot">The decoded snapshot to apply.</param>
    /// <param name="changes">The sink that receives entity-level changes, or <see langword="null"/>.</param>
    /// <returns>What happened to the snapshot and how many records were applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The method either applies the entire snapshot or mutates nothing; a partial application is
    /// never observable. Applying a snapshot with no records still advances the sequence and records
    /// the acknowledgement, because it is a valid heartbeat.
    /// </remarks>
    public ReplicaApplyResult Apply(ReplicaSnapshot snapshot, IReplicaChangeSink? changes = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.Keyframe ? ApplyKeyframe(snapshot, changes) : ApplyDelta(snapshot, changes);
    }

    /// <summary>Drops every entity and forgets the applied sequence and acknowledgement.</summary>
    /// <remarks>
    /// Reset is for a reconnect or a zone change. It is never called by <see cref="Apply"/>: a
    /// keyframe resets the live set internally but keeps the sequence bookkeeping of the snapshot it
    /// carries. Reset also discards entity instances, so a reconnect re-creates them from the next
    /// spawn.
    /// </remarks>
    public void Reset()
    {
        _byWireId.Clear();
        _byKey.Clear();
        _reusable.Clear();
        _knownAliases.Clear();
        LastSnapshotSequence = 0;
        LastAckedInputSequence = 0;
        CurrentMap = default;
    }

    private ReplicaApplyResult ApplyDelta(ReplicaSnapshot snapshot, IReplicaChangeSink? changes)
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
            if (Remove(snapshot.Despawns[index].Id, changes))
            {
                despawned++;
            }
        }

        var spawned = 0;
        var dropped = 0;
        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            ReplicaSpawn spawn = snapshot.Spawns[index];
            _knownAliases.Add(spawn.Id.Value);

            if (!spawn.Components.Has<Position>())
            {
                dropped++;
                continue;
            }

            // A repeated spawn of a live entity is an update: announcing it again would replay its arrival.
            if (_byWireId.TryGetValue(spawn.Id.Value, out ReplicaEntity? live))
            {
                ApplyUpdate(live, spawn.Components, snapshot.ServerTick, snapshot.SnapshotSequence, changes);
                continue;
            }

            Add(spawn, snapshot.ServerTick, snapshot.SnapshotSequence, resetHistory: false, changes);
            spawned++;
        }

        var updated = 0;
        var ignored = 0;
        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            ReplicaUpdate update = snapshot.Updates[index];
            if (!_byWireId.TryGetValue(update.Id.Value, out ReplicaEntity? entity))
            {
                // The alias is known but not renderable: a component body this build cannot decode. The
                // record is tolerated, not a protocol violation, so a newer server cannot trap the client
                // in a keyframe loop.
                ignored++;
                continue;
            }

            ApplyUpdate(entity, update.Components, snapshot.ServerTick, snapshot.SnapshotSequence, changes);
            updated++;
        }

        _reusable.Clear();

        LastSnapshotSequence = snapshot.SnapshotSequence;
        LastServerTick = snapshot.ServerTick;
        LastAckedInputSequence = MaxSequence(LastAckedInputSequence, snapshot.AckInputSequence);

        return new ReplicaApplyResult(
            ReplicaApplyStatus.Applied,
            snapshot.SnapshotSequence,
            spawned,
            updated,
            despawned,
            dropped,
            ignored);
    }

    private ReplicaApplyResult ApplyKeyframe(ReplicaSnapshot snapshot, IReplicaChangeSink? changes)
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

        // A keyframe is authoritative: its despawns describe aliases the server already forgot, so they
        // are ignored rather than validated against the client's live set. A reset is only announced
        // when there was a live set to replace; a first keyframe has nothing to discard.
        bool replacedLiveSet = _byWireId.Count != 0;
        foreach (ReplicaEntity entity in _byWireId.Values)
        {
            _reusable[entity.Key] = entity;
        }

        _byWireId.Clear();
        _byKey.Clear();
        _knownAliases.Clear();
        if (replacedLiveSet)
        {
            changes?.OnReplicaReset();
        }

        var spawned = 0;
        var dropped = 0;
        for (var index = 0; index < snapshot.Spawns.Count; index++)
        {
            ReplicaSpawn spawn = snapshot.Spawns[index];
            _knownAliases.Add(spawn.Id.Value);

            if (!spawn.Components.Has<Position>())
            {
                dropped++;
                continue;
            }

            Add(spawn, snapshot.ServerTick, snapshot.SnapshotSequence, resetHistory: true, changes);
            spawned++;
        }

        _reusable.Clear();

        LastSnapshotSequence = snapshot.SnapshotSequence;
        LastServerTick = snapshot.ServerTick;
        LastAckedInputSequence = snapshot.AckInputSequence;

        return new ReplicaApplyResult(
            ReplicaApplyStatus.Applied,
            snapshot.SnapshotSequence,
            spawned,
            0,
            0,
            dropped,
            0);
    }

    /// <summary>
    /// Validates a delta against the replica without mutating it.
    /// </summary>
    /// <param name="snapshot">The delta to validate.</param>
    /// <returns><see langword="true"/> when the snapshot can be applied atomically.</returns>
    private bool ValidateDelta(ReplicaSnapshot snapshot)
    {
        var despawned = new HashSet<uint>();
        var freedKeys = new HashSet<EntityKey>();
        for (var index = 0; index < snapshot.Despawns.Count; index++)
        {
            WireEntityId id = snapshot.Despawns[index].Id;
            if (id.IsNone || !despawned.Add(id.Value))
            {
                return false;
            }

            if (_byWireId.TryGetValue(id.Value, out ReplicaEntity? entity))
            {
                freedKeys.Add(entity.Key);
            }
        }

        var updated = new HashSet<uint>();
        for (var index = 0; index < snapshot.Updates.Count; index++)
        {
            WireEntityId id = snapshot.Updates[index].Id;
            if (id.IsNone || !updated.Add(id.Value) || !_knownAliases.Contains(id.Value))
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
            ReplicaSpawn spawn = snapshot.Spawns[index];

            // The spawn and despawn sections are disjoint by protocol.
            if (despawned.Contains(spawn.Id.Value))
            {
                return false;
            }

            // A delta repeats a spawn until it is acknowledged, but may not rebind a live alias.
            if (_knownAliases.Contains(spawn.Id.Value))
            {
                if (_byWireId.TryGetValue(spawn.Id.Value, out ReplicaEntity? live) && live.Key != spawn.Key)
                {
                    return false;
                }

                continue;
            }

            // A durable key may only move to a new alias when the snapshot also despawns the old one;
            // otherwise the client cannot tell which alias is authoritative.
            if (_byKey.ContainsKey(spawn.Key) && !freedKeys.Contains(spawn.Key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates the spawn section shape: identity and uniqueness.</summary>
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

    private void Add(
        ReplicaSpawn spawn,
        ulong serverTick,
        uint sequence,
        bool resetHistory,
        IReplicaChangeSink? changes)
    {
        // A keyframe or an alias change re-identifies the same durable entity. The key is the identity
        // the UI holds, so the existing instance is kept and moved instead of being replaced.
        if (_byKey.TryGetValue(spawn.Key, out ReplicaEntity? bound))
        {
            _byWireId.Remove(bound.WireId.Value);
            _byKey.Remove(spawn.Key);
            _reusable[spawn.Key] = bound;
        }

        ReplicaEntity entity;
        if (_reusable.Remove(spawn.Key, out ReplicaEntity? reusable))
        {
            entity = reusable;
            entity.ApplyAlias(spawn.Id);
            entity.ApplySpawn(spawn.Components, serverTick, sequence, resetHistory);
        }
        else
        {
            entity = new ReplicaEntity(spawn.Id, spawn.Key, spawn.Kind);
            entity.ApplySpawn(spawn.Components, serverTick, sequence, resetHistory);
        }

        _byWireId[spawn.Id.Value] = entity;
        _byKey[spawn.Key] = entity;
        changes?.OnEntitySpawned(entity);
    }

    private bool Remove(WireEntityId id, IReplicaChangeSink? changes)
    {
        _knownAliases.Remove(id.Value);

        if (!_byWireId.Remove(id.Value, out ReplicaEntity? entity))
        {
            return false;
        }

        _byKey.Remove(entity.Key);
        _reusable[entity.Key] = entity;
        changes?.OnEntityDespawned(entity);
        return true;
    }

    private static void ApplyUpdate(
        ReplicaEntity entity,
        in ReplicaComponentSet components,
        ulong serverTick,
        uint sequence,
        IReplicaChangeSink? changes)
    {
        PositionView previous = entity.Position;
        var previousVitals = entity.Vitals;

        entity.ApplyUpdate(components, serverTick, sequence);
        if (changes is null)
        {
            return;
        }

        bool positionChanged = entity.Position.Tile != previous.Tile || entity.Position.World != previous.World;
        bool died = previousVitals.Hp > 0 && entity.Vitals.Hp <= 0;
        changes.OnEntityUpdated(entity, previous, positionChanged, died);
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
