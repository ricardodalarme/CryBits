using System.Buffers;
using CryBits.Core.Ids;

namespace CryBits.Protocol.Snapshots;

/// <summary>
/// Session view of the aliases a client has observed.
/// </summary>
/// <remarks>
/// <para>
/// The alias table is replica state, not snapshot state: a delta may reference an
/// alias created by an earlier snapshot. Supplying the table to
/// <see cref="SnapshotCodec.Read(ReadOnlySequence{byte}, SnapshotAliasTable)"/> lets
/// the decoder reject an update or despawn for an alias the client has never seen.
/// </para>
/// <para>
/// A snapshot is applied to the table only after the whole payload decoded, so a
/// malformed snapshot never leaves a partial alias binding behind.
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

    internal void Add(Dictionary<uint, EntityKey> aliases)
    {
        foreach (KeyValuePair<uint, EntityKey> alias in aliases)
        {
            _keys[alias.Key] = alias.Value;
        }
    }
}
