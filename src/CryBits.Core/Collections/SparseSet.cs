using System.Diagnostics.CodeAnalysis;

namespace CryBits.Core.Collections;

/// <summary>
/// A dense set keyed by non-negative integer ids, with a sparse id-to-index map.
/// </summary>
/// <remarks>
/// <para>
/// Values are stored contiguously in a dense array, so iterating <see cref="DenseValues"/> is cache
/// friendly and never visits empty slots. The sparse map translates an id into its dense index, which
/// makes <see cref="Contains"/> and <see cref="TryGet"/> constant time.
/// </para>
/// <para>
/// Removal swaps the last element into the removed slot and repairs the sparse map, so dense order is
/// not insertion order. Dense order is deterministic for a given mutation history, but it is not
/// canonical: two sets holding the same ids can order them differently depending on how they were
/// built. Replaying the same mutation history into <see cref="DenseIds"/> is therefore reproducible,
/// but the order must never be treated as canonical. For state hashing or any other canonical output,
/// sort by entity key or iterate ids in ascending order instead.
/// </para>
/// <para>
/// The sparse map grows with the largest id ever used, not with <see cref="Count"/>. Ids are expected
/// to be compact indices such as entity slots; do not use them as large opaque keys.
/// </para>
/// </remarks>
/// <typeparam name="T">The stored value type.</typeparam>
public sealed class SparseSet<T>
{
    private const int MinimumCapacity = 4;

    /// <summary>Dense id per dense index.</summary>
    private int[] _denseIds;

    /// <summary>Dense index plus one per id; zero means the id is absent.</summary>
    private int[] _sparseIndex;

    /// <summary>Dense value per dense index.</summary>
    private T[] _values;

    /// <summary>Initializes an empty set.</summary>
    public SparseSet()
    {
        _denseIds = [];
        _sparseIndex = [];
        _values = [];
    }

    /// <summary>The number of values in the set.</summary>
    public int Count { get; private set; }

    /// <summary>The dense values, valid for <see cref="Count"/> entries.</summary>
    /// <remarks>
    /// The span is a view over internal storage: take it fresh after every mutation and do not keep it
    /// across a mutation.
    /// </remarks>
    public ReadOnlySpan<T> DenseValues => _values.AsSpan(0, Count);

    /// <summary>The dense ids, valid for <see cref="Count"/> entries and parallel to <see cref="DenseValues"/>.</summary>
    public ReadOnlySpan<int> DenseIds => _denseIds.AsSpan(0, Count);

    /// <summary>Determines whether an id is present.</summary>
    /// <param name="id">The id to test. Negative ids are never present.</param>
    /// <returns><see langword="true"/> when the id is present.</returns>
    public bool Contains(int id) => id >= 0 && id < _sparseIndex.Length && _sparseIndex[id] != 0;

    /// <summary>Gets the value for an id.</summary>
    /// <param name="id">The id to look up.</param>
    /// <param name="value">The stored value, or <see langword="default"/> when the id is absent.</param>
    /// <returns><see langword="true"/> when the id is present.</returns>
    public bool TryGet(int id, [MaybeNullWhen(false)] out T value)
    {
        if (id >= 0 && id < _sparseIndex.Length && _sparseIndex[id] != 0)
        {
            value = _values[_sparseIndex[id] - 1];
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Adds a value for an id that must not already be present.</summary>
    /// <param name="id">The non-negative id to add.</param>
    /// <param name="value">The value to store.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is negative or too large.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="id"/> is already present.</exception>
    public void Add(int id, T value)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "The id must not be negative.");
        }

        EnsureSparseCapacity(id);

        if (_sparseIndex[id] != 0)
        {
            throw new InvalidOperationException($"The id {id} is already present in the set.");
        }

        EnsureDenseCapacity(Count + 1);

        _denseIds[Count] = id;
        _values[Count] = value;
        Count++;
        _sparseIndex[id] = Count;
    }

    /// <summary>Stores a value for an id, adding it when it is absent.</summary>
    /// <param name="id">The non-negative id to set.</param>
    /// <param name="value">The value to store.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is negative or too large.</exception>
    public void Set(int id, T value)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "The id must not be negative.");
        }

        if (id < _sparseIndex.Length && _sparseIndex[id] != 0)
        {
            _values[_sparseIndex[id] - 1] = value;
            return;
        }

        Add(id, value);
    }

    /// <summary>Removes an id and swaps the last dense element into its slot.</summary>
    /// <param name="id">The id to remove. Negative ids are ignored.</param>
    /// <returns><see langword="true"/> when the id was present and has been removed.</returns>
    public bool Remove(int id)
    {
        if (id < 0 || id >= _sparseIndex.Length)
        {
            return false;
        }

        var entry = _sparseIndex[id];
        if (entry == 0)
        {
            return false;
        }

        var index = entry - 1;
        var last = Count - 1;

        if (index != last)
        {
            var movedId = _denseIds[last];
            _denseIds[index] = movedId;
            _values[index] = _values[last];
            _sparseIndex[movedId] = index + 1;
        }

        _values[last] = default!;
        _sparseIndex[id] = 0;
        Count--;
        return true;
    }

    /// <summary>Gets the value at a dense index.</summary>
    /// <param name="denseIndex">The dense index, from zero to <see cref="Count"/> - 1.</param>
    /// <returns>The value stored at <paramref name="denseIndex"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="denseIndex"/> is outside the dense range.</exception>
    public T GetAt(int denseIndex)
    {
        if (denseIndex < 0 || denseIndex >= Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(denseIndex),
                denseIndex,
                "The dense index is outside the set."
            );
        }

        return _values[denseIndex];
    }

    /// <summary>Gets the id at a dense index.</summary>
    /// <param name="denseIndex">The dense index, from zero to <see cref="Count"/> - 1.</param>
    /// <returns>The id stored at <paramref name="denseIndex"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="denseIndex"/> is outside the dense range.</exception>
    public int IdAt(int denseIndex)
    {
        if (denseIndex < 0 || denseIndex >= Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(denseIndex),
                denseIndex,
                "The dense index is outside the set."
            );
        }

        return _denseIds[denseIndex];
    }

    /// <summary>Removes every value while keeping the allocated capacity.</summary>
    public void Clear()
    {
        Array.Clear(_values, 0, Count);
        Array.Clear(_sparseIndex);
        Count = 0;
    }

    /// <summary>Grows the dense arrays so that one more value fits.</summary>
    private void EnsureDenseCapacity(int required)
    {
        if (required <= _values.Length)
        {
            return;
        }

        var capacity = System.Math.Max(MinimumCapacity, _values.Length);
        while (capacity < required)
        {
            if (capacity >= Array.MaxLength)
            {
                throw new InvalidOperationException("The sparse set has reached the maximum array length.");
            }

            capacity = (int)System.Math.Min((long)capacity * 2, Array.MaxLength);
        }

        Array.Resize(ref _values, capacity);
        Array.Resize(ref _denseIds, capacity);
    }

    /// <summary>Grows the sparse map so that <paramref name="id"/> is addressable.</summary>
    private void EnsureSparseCapacity(int id)
    {
        if (id < _sparseIndex.Length)
        {
            return;
        }

        if (id >= Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "The id is too large for a sparse set.");
        }

        var capacity = System.Math.Max(MinimumCapacity, _sparseIndex.Length);
        while (capacity <= id)
        {
            capacity = (int)System.Math.Min((long)capacity * 2, Array.MaxLength);
        }

        Array.Resize(ref _sparseIndex, capacity);
    }
}
