using CryBits.Core.Collections;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The per-tick record of changed entities and structural changes.
/// </summary>
/// <remarks>
/// <para>
/// There is exactly one change notion for component data: a write marks the entity index dirty and
/// records the component id in that entity's mask, together with the world's new global revision.
/// There is no separate "dirty" and "changed" path, and a no-op write still bumps the revision.
/// </para>
/// <para>
/// <see cref="DirtyIndices"/> is held in marking order, which is deterministic for a given tick but
/// is not sorted. Consumers that need canonical order sort by entity key or by slot index.
/// </para>
/// <para>
/// Structural changes are recorded but do not by themselves add the entity to
/// <see cref="DirtyIndices"/>: a spawn or despawn is already described by its structural record, and a
/// component add or remove carries no value to encode. Because slot indices are reused, a destroyed
/// entity's mask is forgotten through <see cref="Forget"/> so that the next entity in the same slot
/// cannot inherit stale component bits.
/// </para>
/// </remarks>
public sealed class ChangeSet
{
    private const int MinimumCapacity = 4;

    private BitSet256[] _masks;
    private bool[] _dirty;
    private int[] _dirtyIndices;
#pragma warning disable IDE0032 // Public get-only properties must stay read-only in reflection.
    private int _dirtyCount;
#pragma warning restore IDE0032
    private StructuralChange[] _structuralChanges;
    private int _structuralCount;

    /// <summary>Initializes an empty change set.</summary>
    public ChangeSet()
    {
        _masks = [];
        _dirty = [];
        _dirtyIndices = [];
        _structuralChanges = [];
    }

    /// <summary>The number of distinct dirty entity indices in this tick.</summary>
    public int DirtyCount => _dirtyCount;

    /// <summary>The dirty entity indices, in marking order.</summary>
    public ReadOnlySpan<int> DirtyIndices => _dirtyIndices.AsSpan(0, _dirtyCount);

    /// <summary>The structural changes recorded in this tick, in recording order.</summary>
    public ReadOnlySpan<StructuralChange> StructuralChanges => _structuralChanges.AsSpan(0, _structuralCount);

    /// <summary>Gets the mask of component ids written for an entity index.</summary>
    /// <param name="entityIndex">The entity slot index.</param>
    /// <returns>The mask, or the empty bitset when the index was never marked.</returns>
    public BitSet256 ComponentMask(int entityIndex)
    {
        if ((uint)entityIndex < (uint)_masks.Length)
        {
            return _masks[entityIndex];
        }

        return default;
    }

    /// <summary>Marks an entity index dirty and records a written component id.</summary>
    /// <param name="entityIndex">The entity slot index, which must not be negative.</param>
    /// <param name="componentId">The component identity, from 1 to 255 inclusive.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="entityIndex"/> is negative or <paramref name="componentId"/> is 0 or 256 or greater.
    /// </exception>
    public void Mark(int entityIndex, ushort componentId)
    {
        if (entityIndex < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entityIndex),
                entityIndex,
                "The entity index must not be negative."
            );
        }

        if (componentId is 0 or >= BitSet256.Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(componentId),
                componentId,
                $"The component id must be between 1 and {BitSet256.Capacity - 1}."
            );
        }

        EnsureCapacity(entityIndex + 1);

        if (!_dirty[entityIndex])
        {
            _dirty[entityIndex] = true;
            _dirtyIndices[_dirtyCount++] = entityIndex;
        }

        _masks[entityIndex].Set(componentId);
    }

    /// <summary>Forgets every change recorded for an entity index.</summary>
    /// <param name="entityIndex">The entity slot index whose record must be dropped.</param>
    /// <remarks>
    /// The mask is cleared and the index is swap-removed from <see cref="DirtyIndices"/>, so a slot
    /// that is destroyed and reused within the same tick starts with no inherited component bits.
    /// Indices that are not dirty, or that lie beyond the tracked capacity, are ignored.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="entityIndex"/> is negative.</exception>
    public void Forget(int entityIndex)
    {
        if (entityIndex < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entityIndex),
                entityIndex,
                "The entity index must not be negative."
            );
        }

        if ((uint)entityIndex >= (uint)_dirty.Length || !_dirty[entityIndex])
        {
            return;
        }

        _dirty[entityIndex] = false;
        _masks[entityIndex] = default;

        for (var i = 0; i < _dirtyCount; i++)
        {
            if (_dirtyIndices[i] != entityIndex)
            {
                continue;
            }

            _dirtyIndices[i] = _dirtyIndices[_dirtyCount - 1];
            _dirtyIndices[_dirtyCount - 1] = 0;
            _dirtyCount--;
            return;
        }
    }

    /// <summary>Appends a structural change for this tick.</summary>
    /// <param name="change">The immutable change record.</param>
    public void MarkStructural(in StructuralChange change)
    {
        if (_structuralCount == _structuralChanges.Length)
        {
            var capacity =
                _structuralChanges.Length == 0
                    ? MinimumCapacity
                    : (int)Math.Min((long)_structuralChanges.Length * 2, Array.MaxLength);
            Array.Resize(ref _structuralChanges, capacity);
        }

        _structuralChanges[_structuralCount++] = change;
    }

    /// <summary>Drops every structural record after the supplied count, keeping earlier entries intact.</summary>
    /// <param name="count">The number of leading structural records to keep.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is negative or greater than the current structural record count.
    /// </exception>
    /// <remarks>
    /// Used by an all-or-nothing rollback such as a failed <see cref="World.CopyTo"/>: the target world
    /// must not keep the spawn and component additions of an entity that was removed again in the same
    /// operation. Dirty indices are not touched because structural changes never mark an entity dirty.
    /// </remarks>
    internal void TruncateStructural(int count)
    {
        if ((uint)count > (uint)_structuralCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(count),
                count,
                $"The change set records {_structuralCount} structural changes; cannot truncate to {count}."
            );
        }

        if (count == _structuralCount)
        {
            return;
        }

        Array.Clear(_structuralChanges, count, _structuralCount - count);
        _structuralCount = count;
    }

    /// <summary>Clears every dirty index, mask, and structural record while keeping the capacity.</summary>
    public void Clear()
    {
        for (var i = 0; i < _dirtyCount; i++)
        {
            var index = _dirtyIndices[i];
            _dirty[index] = false;
            _masks[index] = default;
        }

        Array.Clear(_dirtyIndices, 0, _dirtyCount);
        Array.Clear(_structuralChanges, 0, _structuralCount);
        _dirtyCount = 0;
        _structuralCount = 0;
    }

    /// <summary>Grows the tracking arrays so that an entity index fits.</summary>
    /// <param name="entityCapacity">The number of entity indices that must fit.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="entityCapacity"/> is negative.</exception>
    public void EnsureCapacity(int entityCapacity)
    {
        if (entityCapacity < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entityCapacity),
                entityCapacity,
                "The capacity must not be negative."
            );
        }

        if (entityCapacity <= _masks.Length)
        {
            return;
        }

        if (entityCapacity > Array.MaxLength)
        {
            throw new InvalidOperationException("The change set has reached the maximum array length.");
        }

        var capacity = Math.Max(MinimumCapacity, _masks.Length);
        while (capacity < entityCapacity)
        {
            capacity = (int)Math.Min((long)capacity * 2, Array.MaxLength);
        }

        Array.Resize(ref _masks, capacity);
        Array.Resize(ref _dirty, capacity);
        Array.Resize(ref _dirtyIndices, capacity);
    }
}
