using CryBits.Core.Ids;

namespace CryBits.Server.Interest;

/// <summary>
/// The session-scoped alias bindings of one observer.
/// </summary>
/// <remarks>
/// <para>
/// An alias is a compact <see cref="WireEntityId"/> the client uses instead of the durable
/// <see cref="EntityKey"/>. The table binds both identities so replication can translate in either
/// direction, and it owns the free-list that makes assignment deterministic.
/// </para>
/// <para>
/// Assignment is deterministic: the lowest free wire id is chosen, and a batch assigns in ascending
/// entity index order. A released alias returns to the free list, so capacity is bounded, but a
/// still-bound alias is never handed to a second entity: a duplicate binding is a server invariant
/// failure, and a client referencing an unknown alias is a protocol error.
/// </para>
/// <para>
/// A handle is bound once. Rebinding the same handle to a different key, or the same key to a
/// different live handle, is rejected instead of silently overwriting the binding, because both
/// cases mean an entity was recycled without releasing its alias.
/// </para>
/// <para>
/// The table is not thread-safe. It is owned by the tick thread that owns the observer.
/// </para>
/// </remarks>
public sealed class ObserverAliasTable
{
    private readonly Dictionary<uint, Binding> _byAlias;
    private readonly Dictionary<EntityHandle, WireEntityId> _byHandle;
    private readonly Dictionary<EntityKey, WireEntityId> _byKey;
    private readonly SortedSet<uint> _free = [];
    private readonly List<WireEntityId> _live = [];
    private int _next;

    /// <summary>Creates an empty alias table.</summary>
    /// <param name="capacity">The maximum number of simultaneously bound aliases.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public ObserverAliasTable(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        Capacity = capacity;
        _byAlias = new Dictionary<uint, Binding>(capacity);
        _byHandle = new Dictionary<EntityHandle, WireEntityId>(capacity);
        _byKey = new Dictionary<EntityKey, WireEntityId>(capacity);
    }

    /// <summary>The maximum number of simultaneously bound aliases.</summary>
    public int Capacity { get; }

    /// <summary>The number of aliases currently bound.</summary>
    public int Count => _byAlias.Count;

    /// <summary>The number of aliases still available.</summary>
    public int Free => Capacity - _byAlias.Count;

    /// <summary>The live aliases, ascending by numeric value.</summary>
    public IReadOnlyCollection<WireEntityId> LiveAliases => _live;

    /// <summary>Binds an entity, choosing the lowest free alias.</summary>
    /// <param name="handle">The process-local handle of the entity.</param>
    /// <param name="key">The durable identity of the entity.</param>
    /// <param name="alias">The alias bound to the entity, or <see cref="WireEntityId.None"/> when full.</param>
    /// <returns><see langword="true"/> when the entity is bound; <see langword="false"/> when the table is full.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="handle"/> is <see cref="EntityHandle.None"/> or <paramref name="key"/> is empty.
    /// </exception>
    /// <exception cref="AliasCollisionException">
    /// The handle is already bound to a different key, or the key is already bound to another live
    /// handle.
    /// </exception>
    public bool TryAssign(EntityHandle handle, EntityKey key, out WireEntityId alias)
    {
        if (handle.IsNone)
        {
            throw new ArgumentException("The entity handle must not be none.", nameof(handle));
        }

        if (key.IsEmpty)
        {
            throw new ArgumentException("The entity key must not be empty.", nameof(key));
        }

        if (_byHandle.TryGetValue(handle, out var existing))
        {
            if (_byAlias[existing.Value].Key != key)
            {
                throw new AliasCollisionException(
                    $"The handle {handle} is already bound to a different entity key.");
            }

            alias = existing;
            return true;
        }

        if (_byKey.TryGetValue(key, out var bound))
        {
            throw new AliasCollisionException(
                $"The entity key is already bound to the live alias {bound}; an alias is never reused while live.");
        }

        uint value;
        if (_free.Count > 0)
        {
            value = _free.Min;
            _free.Remove(value);
        }
        else if (_next < Capacity)
        {
            value = (uint)_next;
            _next++;
        }
        else
        {
            alias = WireEntityId.None;
            return false;
        }

        alias = new WireEntityId(value);
        _byAlias.Add(value, new Binding(handle, key));
        _byHandle.Add(handle, alias);
        _byKey.Add(key, alias);
        InsertLive(alias);
        return true;
    }

    /// <summary>Binds an entity, choosing the lowest free alias.</summary>
    /// <param name="handle">The process-local handle of the entity.</param>
    /// <param name="key">The durable identity of the entity.</param>
    /// <returns>The alias bound to the entity.</returns>
    /// <exception cref="AliasCapacityExceededException">Every alias is bound to a live entity.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="handle"/> is <see cref="EntityHandle.None"/> or <paramref name="key"/> is empty.
    /// </exception>
    /// <exception cref="AliasCollisionException">The handle or the key is already bound.</exception>
    public WireEntityId Assign(EntityHandle handle, EntityKey key) =>
        TryAssign(handle, key, out var alias)
            ? alias
            : throw new AliasCapacityExceededException(Capacity);

    /// <summary>Gets the alias bound to a handle.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="alias">The bound alias when the handle is bound.</param>
    /// <returns><see langword="true"/> when the handle is bound.</returns>
    public bool TryGetAlias(EntityHandle handle, out WireEntityId alias) =>
        _byHandle.TryGetValue(handle, out alias);

    /// <summary>Gets the handle bound to an alias.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <param name="handle">The bound handle when the alias is live.</param>
    /// <returns><see langword="true"/> when the alias is bound.</returns>
    public bool TryResolve(WireEntityId alias, out EntityHandle handle)
    {
        if (_byAlias.TryGetValue(alias.Value, out var binding))
        {
            handle = binding.Handle;
            return true;
        }

        handle = EntityHandle.None;
        return false;
    }

    /// <summary>Gets both identities bound to an alias.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <param name="handle">The bound handle when the alias is live.</param>
    /// <param name="key">The bound durable key when the alias is live.</param>
    /// <returns><see langword="true"/> when the alias is bound.</returns>
    public bool TryResolve(WireEntityId alias, out EntityHandle handle, out EntityKey key)
    {
        if (_byAlias.TryGetValue(alias.Value, out var binding))
        {
            handle = binding.Handle;
            key = binding.Key;
            return true;
        }

        handle = EntityHandle.None;
        key = EntityKey.Empty;
        return false;
    }

    /// <summary>Resolves an alias, treating an unknown alias as a protocol error.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <returns>The bound handle.</returns>
    /// <exception cref="UnknownAliasException">The alias is not bound to a live entity.</exception>
    public EntityHandle Resolve(WireEntityId alias) =>
        _byAlias.TryGetValue(alias.Value, out var binding)
            ? binding.Handle
            : throw new UnknownAliasException(alias);

    /// <summary>Releases the alias bound to a handle.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when an alias was released.</returns>
    public bool Release(EntityHandle handle)
    {
        if (!_byHandle.Remove(handle, out var alias))
        {
            return false;
        }

        ReleaseCore(alias.Value);
        return true;
    }

    /// <summary>Releases an alias.</summary>
    /// <param name="alias">The session-scoped alias.</param>
    /// <returns><see langword="true"/> when an alias was released.</returns>
    public bool Release(WireEntityId alias)
    {
        if (!_byAlias.ContainsKey(alias.Value))
        {
            return false;
        }

        _byHandle.Remove(_byAlias[alias.Value].Handle);
        ReleaseCore(alias.Value);
        return true;
    }

    /// <summary>Drops every binding and returns the whole alias range to the free list.</summary>
    public void Clear()
    {
        _byAlias.Clear();
        _byHandle.Clear();
        _byKey.Clear();
        _free.Clear();
        _live.Clear();
        _next = 0;
    }

    /// <summary>Gets the durable key bound to a handle.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="key">The bound durable key when the handle is bound.</param>
    /// <returns><see langword="true"/> when the handle is bound.</returns>
    public bool TryGetKey(EntityHandle handle, out EntityKey key)
    {
        if (_byHandle.TryGetValue(handle, out var alias))
        {
            key = _byAlias[alias.Value].Key;
            return true;
        }

        key = EntityKey.Empty;
        return false;
    }

    /// <summary>Removes one binding and returns its alias to the free list.</summary>
    private void ReleaseCore(uint value)
    {
        var binding = _byAlias[value];
        _byAlias.Remove(value);
        _byKey.Remove(binding.Key);
        _free.Add(value);
        _live.Remove(new WireEntityId(value));
    }

    /// <summary>Inserts an alias into the ascending live list.</summary>
    private void InsertLive(WireEntityId alias)
    {
        var index = _live.BinarySearch(alias);
        if (index < 0)
        {
            _live.Insert(~index, alias);
        }
    }

    /// <summary>One alias binding.</summary>
    private readonly record struct Binding(EntityHandle Handle, EntityKey Key);
}
