using System.Buffers;
using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Session view of the aliases a client has observed.
/// </summary>
/// <remarks>
/// <para>
/// The alias table is replica state, not snapshot state: a delta may reference an
/// alias created by an earlier snapshot. Supplying the table to
/// <see cref="SnapshotCodec.Read(ReadOnlySequence{byte}, SnapshotAliasTable)"/> lets
/// the decoder reject an update or despawn for an alias the client has never seen.
/// Decoding never mutates the table.
/// </para>
/// <para>
/// The table changes only when the caller commits an applied snapshot with
/// <see cref="Apply(in SnapshotReadResult)"/>. Committing removes every alias the
/// snapshot despawned, then binds its spawns, so the table tracks the live
/// replica instead of growing forever. Alias reuse is across snapshots only: a
/// single snapshot may not spawn and despawn the same alias, because the codec
/// rejects that as <see cref="SnapshotErrorCode.ConflictingAlias"/>.
/// </para>
/// <para>
/// A keyframe is authoritative: applying one clears the table before binding its
/// spawns, so a stale binding, including an alias the keyframe does not mention,
/// cannot survive a journal-gap recovery. A delta may not rebind a still-bound
/// alias to a different key; the server must send an explicit despawn first.
/// </para>
/// <para>
/// A snapshot the baseline tracker supersedes never reaches
/// <see cref="Apply(in SnapshotReadResult)"/> and therefore cannot leak a
/// binding.
/// </para>
/// </remarks>
public sealed class SnapshotAliasTable
{
    private readonly Dictionary<uint, EntityKey> _keys = new();

    /// <summary>Number of aliases currently bound.</summary>
    public int Count => _keys.Count;

    /// <summary>Looks up the durable key bound to an alias.</summary>
    /// <param name="id">Session-scoped alias.</param>
    /// <param name="key">Bound entity key when the alias is known.</param>
    /// <returns><see langword="true"/> when the alias is bound.</returns>
    public bool TryGet(WireEntityId id, out EntityKey key)
    {
        return _keys.TryGetValue(id.Value, out key);
    }

    /// <summary>Binds an alias explicitly.</summary>
    /// <param name="id">Session-scoped alias; <see cref="WireEntityId.None"/> is rejected.</param>
    /// <param name="key">Durable entity key.</param>
    /// <exception cref="ArgumentException">The alias is the reserved none value.</exception>
    public void Set(WireEntityId id, EntityKey key)
    {
        if (id.IsNone)
        {
            throw new ArgumentException("The none alias cannot be bound.", nameof(id));
        }

        _keys[id.Value] = key;
    }

    /// <summary>Drops every binding.</summary>
    public void Clear()
    {
        _keys.Clear();
    }

    /// <summary>
    /// Commits a successfully applied snapshot to the replica alias table.
    /// </summary>
    /// <param name="snapshot">Decoded snapshot the caller is applying.</param>
    /// <exception cref="ArgumentException">
    /// The snapshot did not decode successfully, or a delta spawn rebinds a
    /// still-bound alias to a different key without an explicit despawn in this
    /// snapshot.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Call this only after the decoded snapshot passed the baseline check and was
    /// applied to the replica: decoding alone never mutates the table, and a
    /// keyframe must be committed only once
    /// <see cref="SnapshotBaselineTracker"/> accepted it. A keyframe bypasses delta
    /// ordering, so its aliases are authoritative rather than a continuation of the
    /// delta stream.
    /// </para>
    /// <para>
    /// The commit is atomic. Every delta spawn is validated against the current
    /// bindings first, then despawns are removed and spawns are bound, so a
    /// rejected rebind leaves the table exactly as it was. A keyframe clears the
    /// table before binding, which drops stale bindings for aliases the keyframe no
    /// longer carries.
    /// </para>
    /// </remarks>
    public void Apply(in SnapshotReadResult snapshot)
    {
        if (!snapshot.Success)
        {
            throw new ArgumentException(
                "Only a successfully decoded snapshot can be applied to the alias table.",
                nameof(snapshot));
        }

        bool isKeyframe = (snapshot.Header.Flags & SnapshotFlags.Keyframe) != 0;
        if (!isKeyframe)
        {
            // Validate the whole spawn set before mutating anything so a rejected
            // rebind cannot leave a half-applied despawn behind.
            for (int i = 0; i < snapshot.Spawns.Count; i++)
            {
                EntitySpawnSnapshot spawn = snapshot.Spawns[i];
                if (_keys.TryGetValue(spawn.Id.Value, out EntityKey existing) && existing != spawn.Key)
                {
                    throw new ArgumentException(
                        "Alias " + spawn.Id + " rebinds a live alias to a different entity key without a despawn.",
                        nameof(snapshot));
                }
            }
        }

        if (isKeyframe)
        {
            _keys.Clear();
        }

        for (int i = 0; i < snapshot.Despawns.Count; i++)
        {
            _keys.Remove(snapshot.Despawns[i].Id.Value);
        }

        for (int i = 0; i < snapshot.Spawns.Count; i++)
        {
            EntitySpawnSnapshot spawn = snapshot.Spawns[i];
            _keys[spawn.Id.Value] = spawn.Key;
        }
    }
}
