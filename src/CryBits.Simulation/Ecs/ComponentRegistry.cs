using CryBits.Core.Collections;
using CryBits.Core.Ids;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The explicit component type registry of a world.
/// </summary>
/// <remarks>
/// <para>
/// Registration is explicit and deterministic: no reflection scanning, no assembly discovery, and no
/// implicit ids. A component id or a component type can be registered at most once.
/// </para>
/// <para>
/// A component id is a stable <see cref="ushort"/> in the range 1..255. Zero is reserved, and ids
/// from 256 upwards are rejected until the entity signature bitset is widened beyond
/// <see cref="BitSet256.Capacity"/> bits.
/// </para>
/// </remarks>
public sealed class ComponentRegistry
{
    private readonly Dictionary<ushort, IComponentColumn> _byId = [];
    private readonly Dictionary<Type, IComponentColumn> _byType = [];
    private readonly List<IComponentColumn> _ordered = [];
    private readonly ReadOnlyCollection<IComponentColumn> _all;

    /// <summary>Initializes an empty registry.</summary>
    public ComponentRegistry() => _all = _ordered.AsReadOnly();

    /// <summary>Every registered column, in registration order.</summary>
    public IReadOnlyCollection<IComponentColumn> All => _all;

    /// <summary>Registers a component type under a stable id and creates its column.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="id">The stable component identity, from 1 to 255 inclusive.</param>
    /// <returns>The new, empty column for the component type.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is 0 or 256 or greater.</exception>
    /// <exception cref="InvalidOperationException">The id or the type is already registered.</exception>
    public ComponentColumn<T> Register<T>(ushort id)
        where T : unmanaged
    {
        if (id == 0 || id >= BitSet256.Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(id),
                id,
                $"The component id must be between 1 and {BitSet256.Capacity - 1}.");
        }

        if (_byId.TryGetValue(id, out var existing))
        {
            throw new InvalidOperationException(
                $"The component id {id} is already registered for {existing.ComponentType.Name}.");
        }

        if (_byType.TryGetValue(typeof(T), out var duplicate))
        {
            throw new InvalidOperationException(
                $"The component type {typeof(T).Name} is already registered with id {duplicate.Id}.");
        }

        var column = new ComponentColumn<T>(id);
        _byId.Add(id, column);
        _byType.Add(typeof(T), column);
        _ordered.Add(column);
        return column;
    }

    /// <summary>Gets a registered column by component type.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <returns>The registered column.</returns>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public ComponentColumn<T> Get<T>()
        where T : unmanaged
    {
        if (_byType.TryGetValue(typeof(T), out var column))
        {
            return (ComponentColumn<T>)column;
        }

        throw new KeyNotFoundException($"The component type {typeof(T).Name} is not registered.");
    }

    /// <summary>Gets a registered column by component id.</summary>
    /// <param name="id">The component identity.</param>
    /// <returns>The registered column.</returns>
    /// <exception cref="KeyNotFoundException">The component id is not registered.</exception>
    public IComponentColumn Get(ushort id)
    {
        if (_byId.TryGetValue(id, out var column))
        {
            return column;
        }

        throw new KeyNotFoundException($"The component id {id} is not registered.");
    }

    /// <summary>Tries to get a registered column by component type.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="column">The registered column, when found.</param>
    /// <returns><see langword="true"/> when the component type is registered.</returns>
    public bool TryGet<T>([MaybeNullWhen(false)] out ComponentColumn<T> column)
        where T : unmanaged
    {
        if (_byType.TryGetValue(typeof(T), out var found))
        {
            column = (ComponentColumn<T>)found;
            return true;
        }

        column = null;
        return false;
    }

    /// <summary>Tries to get a registered column by component id.</summary>
    /// <param name="id">The component identity.</param>
    /// <param name="column">The registered column, when found.</param>
    /// <returns><see langword="true"/> when the id is registered.</returns>
    public bool TryGet(ushort id, [MaybeNullWhen(false)] out IComponentColumn column) =>
        _byId.TryGetValue(id, out column);

    /// <summary>Removes every registration and empties every column.</summary>
    /// <remarks>
    /// The registry is intended to be configured once per world; this method exists for deterministic
    /// test and world teardown. Previously handed out column references become detached.
    /// </remarks>
    public void Clear()
    {
        for (var i = 0; i < _ordered.Count; i++)
        {
            ((IComponentColumnMutator)_ordered[i]).ClearOwners();
        }

        _byId.Clear();
        _byType.Clear();
        _ordered.Clear();
    }

    /// <summary>Removes an entity from every registered column.</summary>
    /// <param name="handle">The handle of the entity being destroyed.</param>
    internal void RemoveAll(EntityHandle handle)
    {
        for (var i = 0; i < _ordered.Count; i++)
        {
            ((IComponentColumnMutator)_ordered[i]).RemoveOwner(handle);
        }
    }
}
