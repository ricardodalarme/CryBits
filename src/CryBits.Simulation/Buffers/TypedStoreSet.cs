using System.Collections.ObjectModel;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Buffers;

/// <summary>
/// The typed, per-type store set shared by <see cref="CommandBuffer"/> and <see cref="EventBuffer"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each payload type gets its own <see cref="List{T}"/>, so insertion order inside a type is exactly the
/// order values were added and no value is boxed. The erasure dictionary maps a payload type to its typed
/// list for lookup only; it is never iterated. The registration list records first-use order so that a
/// caller can audit which types a buffer carries without depending on dictionary or hash order.
/// </para>
/// <para>
/// The store set holds no static state, performs no reflection, and uses no LINQ.
/// </para>
/// </remarks>
internal sealed class TypedStoreSet
{
    private readonly Dictionary<Type, Store> _stores = [];
    private readonly List<Type> _registrationOrder = [];
    private readonly ReadOnlyCollection<Type> _registeredTypes;

    /// <summary>Initializes an empty store set.</summary>
    internal TypedStoreSet() => _registeredTypes = _registrationOrder.AsReadOnly();

    /// <summary>The number of values held across every typed list.</summary>
    internal int Count { get; private set; }

    /// <summary>The payload types the set holds, in first-use order.</summary>
    internal IReadOnlyList<Type> RegisteredTypes => _registeredTypes;

    /// <summary>Appends a value to the typed list of its own type.</summary>
    /// <typeparam name="T">The payload struct type.</typeparam>
    /// <param name="value">The value to store.</param>
    internal void Add<T>(in T value)
        where T : struct
    {
        if (!_stores.TryGetValue(typeof(T), out var store))
        {
            store = new Store<T>();
            _stores.Add(typeof(T), store);
            _registrationOrder.Add(typeof(T));
        }

        ((Store<T>)store).Values.Add(value);
        Count++;
    }

    /// <summary>Gets the stored values of one payload type, in insertion order.</summary>
    /// <typeparam name="T">The payload struct type.</typeparam>
    /// <returns>
    /// A span over the typed list, empty when no value of that type was ever stored. The span is valid
    /// until the next <see cref="Add{T}"/> or <see cref="ClearValues"/>.
    /// </returns>
    internal ReadOnlySpan<T> Span<T>()
        where T : struct
    {
        if (_stores.TryGetValue(typeof(T), out var store) && store is Store<T> typed)
        {
            return CollectionsMarshal.AsSpan(typed.Values);
        }

        return ReadOnlySpan<T>.Empty;
    }

    /// <summary>Gets the number of values stored for one payload type.</summary>
    /// <typeparam name="T">The payload struct type.</typeparam>
    /// <returns>The number of values of that type, or zero when none was ever stored.</returns>
    internal int CountOf<T>()
        where T : struct =>
        _stores.TryGetValue(typeof(T), out var store) && store is Store<T> typed ? typed.Values.Count : 0;

    /// <summary>Removes every typed list, keeping the set empty and unusable until the next add.</summary>
    internal void Clear()
    {
        _stores.Clear();
        _registrationOrder.Clear();
        Count = 0;
    }

    /// <summary>Empties every typed list while keeping the lists allocated.</summary>
    internal void ClearValues()
    {
        for (var i = 0; i < _registrationOrder.Count; i++)
        {
            _stores[_registrationOrder[i]].ClearValues();
        }

        Count = 0;
    }

    /// <summary>The non-generic view of one typed list.</summary>
    private abstract class Store
    {
        /// <summary>Empties the list while keeping its capacity.</summary>
        internal abstract void ClearValues();
    }

    /// <summary>The typed list of one payload type.</summary>
    /// <typeparam name="T">The payload struct type.</typeparam>
    private sealed class Store<T> : Store
        where T : struct
    {
        /// <summary>The stored values, in insertion order.</summary>
        internal List<T> Values { get; } = [];

        /// <inheritdoc />
        internal override void ClearValues() => Values.Clear();
    }
}
