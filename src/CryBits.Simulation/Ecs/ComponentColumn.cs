using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// A sparse-set column that stores one component type per entity slot.
/// </summary>
/// <typeparam name="T">The unmanaged component value type.</typeparam>
/// <remarks>
/// <para>
/// The sparse map translates an entity slot index to a dense index, <c>-1</c> meaning absent. Dense
/// arrays hold owners, values, and revisions contiguously. Removal swaps the last dense entry into
/// the removed slot and repairs the sparse map, so dense order is a function of the mutation history;
/// canonical iteration always goes through ascending entity slots, not dense order.
/// </para>
/// <para>
/// Values are never exposed as mutable references. <see cref="Read"/> returns a read-only reference
/// and <see cref="GetRef"/> is internal so that only the scoped writer can mutate a value.
/// </para>
/// </remarks>
public sealed class ComponentColumn<T> : IComponentColumn
    where T : unmanaged
{
    private const int MinimumCapacity = 4;

    private readonly ushort _id;
    private int[] _sparse;
    private EntityHandle[] _owners;
    private T[] _values;
    private ulong[] _revisions;
    private int _count;

    /// <summary>Initializes an empty column. Registration through <see cref="ComponentRegistry"/> is the only entry point.</summary>
    /// <param name="id">The stable component identity.</param>
    internal ComponentColumn(ushort id)
    {
        _id = id;
        _sparse = [];
        _owners = [];
        _values = [];
        _revisions = [];
    }

    /// <inheritdoc />
    public ushort Id => _id;

    /// <inheritdoc />
    public Type ComponentType => typeof(T);

    /// <inheritdoc />
    public int Count => _count;

    /// <summary>The dense values, parallel to <see cref="Owners"/>, for diagnostics and state hashing.</summary>
    /// <remarks>The span is a view over internal storage: take it fresh after every mutation.</remarks>
    public ReadOnlySpan<T> Values => _values.AsSpan(0, _count);

    /// <summary>The dense owners, parallel to <see cref="Values"/>, for diagnostics and state hashing.</summary>
    /// <remarks>The span is a view over internal storage: take it fresh after every mutation.</remarks>
    public ReadOnlySpan<EntityHandle> Owners => _owners.AsSpan(0, _count);

    /// <summary>Adds the component to an entity.</summary>
    /// <param name="handle">The entity handle that will own the component.</param>
    /// <param name="value">The initial value.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> is <see cref="EntityHandle.None"/>.</exception>
    /// <exception cref="InvalidOperationException">The slot already holds a component for a handle.</exception>
    public void Add(EntityHandle handle, in T value)
    {
        if (handle.IsNone)
        {
            throw new ArgumentException("An entity handle must not be none.", nameof(handle));
        }

        EnsureSparseCapacity(handle.Index);

        var slot = (int)handle.Index;
        if (_sparse[slot] >= 0)
        {
            throw new InvalidOperationException(
                $"The component {_id} is already present on the entity slot {handle.Index}.");
        }

        EnsureDenseCapacity(_count + 1);
        _owners[_count] = handle;
        _values[_count] = value;
        _revisions[_count] = 0;
        _sparse[slot] = _count;
        _count++;
    }

    /// <inheritdoc />
    public bool Has(EntityHandle handle) => TryGetDense(handle, out _);

    /// <summary>Removes the component from an entity and repairs the sparse map.</summary>
    /// <param name="handle">The entity handle to remove from.</param>
    /// <returns><see langword="true"/> when the component was present and has been removed.</returns>
    public bool Remove(EntityHandle handle)
    {
        if (!TryGetDense(handle, out var dense))
        {
            return false;
        }

        var last = _count - 1;
        if (dense != last)
        {
            _owners[dense] = _owners[last];
            _values[dense] = _values[last];
            _revisions[dense] = _revisions[last];
            _sparse[(int)_owners[dense].Index] = dense;
        }

        _owners[last] = EntityHandle.None;
        _values[last] = default;
        _revisions[last] = 0;
        _sparse[(int)handle.Index] = -1;
        _count--;
        return true;
    }

    /// <summary>Reads the component of an entity.</summary>
    /// <param name="handle">The entity handle to read.</param>
    /// <returns>A read-only reference to the stored value.</returns>
    /// <exception cref="InvalidOperationException">The component is not present on the entity.</exception>
    public ref readonly T Read(EntityHandle handle)
    {
        if (!TryGetDense(handle, out var dense))
        {
            throw new InvalidOperationException(
                $"The component {_id} is not present on the entity {handle}.");
        }

        return ref _values[dense];
    }

    /// <summary>Gets a mutable reference to the component of an entity.</summary>
    /// <param name="handle">The entity handle to access.</param>
    /// <returns>A mutable reference to the stored value.</returns>
    /// <exception cref="InvalidOperationException">The component is not present on the entity.</exception>
    /// <remarks>
    /// Internal on purpose: callers outside the assembly mutate values through <c>World.Write</c>, which
    /// bumps the revisions and marks the component dirty.
    /// </remarks>
    internal ref T GetRef(EntityHandle handle)
    {
        if (!TryGetDense(handle, out var dense))
        {
            throw new InvalidOperationException(
                $"The component {_id} is not present on the entity {handle}.");
        }

        return ref _values[dense];
    }

    /// <inheritdoc />
    public ulong Revision(EntityHandle handle) =>
        TryGetDense(handle, out var dense) ? _revisions[dense] : 0;

    /// <summary>Stores the revision of an entity's component.</summary>
    /// <param name="handle">The entity handle to update.</param>
    /// <param name="revision">The new revision.</param>
    /// <exception cref="InvalidOperationException">The component is not present on the entity.</exception>
    public void SetRevision(EntityHandle handle, ulong revision)
    {
        if (!TryGetDense(handle, out var dense))
        {
            throw new InvalidOperationException(
                $"The component {_id} is not present on the entity {handle}.");
        }

        _revisions[dense] = revision;
    }

    /// <inheritdoc />
    public void Clear()
    {
        for (var i = 0; i < _count; i++)
        {
            _sparse[(int)_owners[i].Index] = -1;
        }

        Array.Clear(_owners, 0, _count);
        Array.Clear(_values, 0, _count);
        Array.Clear(_revisions, 0, _count);
        _count = 0;
    }

    /// <summary>Resolves a handle to its dense index, validating bounds, presence, and generation.</summary>
    private bool TryGetDense(EntityHandle handle, out int dense)
    {
        dense = -1;
        if (handle.IsNone || handle.Index >= (uint)_sparse.Length)
        {
            return false;
        }

        var entry = _sparse[(int)handle.Index];
        if (entry < 0 || _owners[entry] != handle)
        {
            // A different generation owns the slot: the handle is stale and must not alias it.
            return false;
        }

        dense = entry;
        return true;
    }

    /// <summary>Grows the sparse map so that the entity slot is addressable.</summary>
    private void EnsureSparseCapacity(uint index)
    {
        if (index < (uint)_sparse.Length)
        {
            return;
        }

        if (index >= Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                "The entity slot index is too large for a component column.");
        }

        var capacity = Math.Max(MinimumCapacity, _sparse.Length);
        while ((uint)capacity <= index)
        {
            capacity = (int)Math.Min((long)capacity * 2, Array.MaxLength);
        }

        var previous = _sparse.Length;
        Array.Resize(ref _sparse, capacity);
        _sparse.AsSpan(previous).Fill(-1);
    }

    /// <summary>Grows the dense arrays so that one more value fits.</summary>
    private void EnsureDenseCapacity(int required)
    {
        if (required <= _values.Length)
        {
            return;
        }

        if (required > Array.MaxLength)
        {
            throw new InvalidOperationException("The component column has reached the maximum array length.");
        }

        var capacity = Math.Max(MinimumCapacity, _values.Length);
        while (capacity < required)
        {
            capacity = (int)Math.Min((long)capacity * 2, Array.MaxLength);
        }

        Array.Resize(ref _owners, capacity);
        Array.Resize(ref _values, capacity);
        Array.Resize(ref _revisions, capacity);
    }
}
