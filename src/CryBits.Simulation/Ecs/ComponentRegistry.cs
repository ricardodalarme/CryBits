using CryBits.Contracts.Modules;
using System.Reflection;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using System.Collections.Immutable;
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
    private readonly List<ISavedComponentColumn> _saved = [];
    private readonly Dictionary<string, ISavedComponentColumn> _savedByName = new(StringComparer.Ordinal);
    private readonly ReadOnlyCollection<IComponentColumn> _all;

    /// <summary>Initializes an empty registry.</summary>
    public ComponentRegistry() => _all = _ordered.AsReadOnly();

    /// <summary>Every registered column, in registration order.</summary>
    public IReadOnlyCollection<IComponentColumn> All => _all;

    /// <summary>Every component column saved with a character, in component id order.</summary>
    public IReadOnlyList<ISavedComponentColumn> Saved => _saved;

    /// <summary>Registers a component type under a stable id and creates its column.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="id">The stable component identity, from 1 to 255 inclusive.</param>
    /// <param name="saveName">
    /// The name a saved component is written under, or <see langword="null"/> when the component is not
    /// saved with the character.
    /// </param>
    /// <returns>The new, empty column for the component type.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is 0 or 256 or greater.</exception>
    /// <exception cref="InvalidOperationException">The id or the type is already registered.</exception>
    /// <exception cref="ArgumentException"><paramref name="saveName"/> is empty or already used.</exception>
    public ComponentColumn<T> Register<T>(ushort id, string? saveName = null)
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

        var column = new ComponentColumn<T>(id, typeof(T).GetCustomAttribute<ComponentAttribute>());
        if (saveName is not null)
        {
            if (string.IsNullOrWhiteSpace(saveName))
            {
                throw new ArgumentException("A saved component needs a non-empty name.", nameof(saveName));
            }

            if (_savedByName.ContainsKey(saveName))
            {
                throw new ArgumentException(
                    $"The saved component name '{saveName}' is already used by another component.",
                    nameof(saveName));
            }

            var saved = new SavedComponentColumn<T>(saveName, column);
            _savedByName.Add(saveName, saved);
            _saved.Add(saved);
        }

        _byId.Add(id, column);
        _byType.Add(typeof(T), column);
        _ordered.Add(column);
        return column;
    }

    /// <summary>Registers every engine component published by <see cref="RpgShared"/>.</summary>
    /// <remarks>
    /// Keeps one single component list across the server, the simulation harness, and tests instead of
    /// hand-copying <see cref="Register{T}"/> calls.
    /// </remarks>
    public void RegisterEngineComponents() => RpgShared.VisitComponents(new EngineRegistrar(this));

    private sealed class EngineRegistrar(ComponentRegistry registry) : IComponentVisitor
    {
        public void Component<T>(string name, ushort number)
            where T : unmanaged =>
            // [Component(Saved = true)] is what the production registry reads too. The other engine
            // components that persist have their own place in the character save.
            registry.Register<T>(
                number,
                typeof(T).GetCustomAttribute<ComponentAttribute>() is { Saved: true } ? name : null);
    }

    /// <summary>Captures every saved component present on an entity into named sections.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to capture.</param>
    /// <param name="now">The current tick.</param>
    /// <returns>The sections in component id order; empty when no saved component is present.</returns>
    /// <remarks>
    /// Capture runs on the tick thread and never mutates the entity. The result is deterministic because
    /// the saved columns stay in component id order.
    /// </remarks>
    public ImmutableArray<ModuleSaveSection> CaptureSaved(World world, EntityHandle handle, Tick now)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (_saved.Count == 0)
        {
            return ImmutableArray<ModuleSaveSection>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<ModuleSaveSection>(_saved.Count);
        for (var index = 0; index < _saved.Count; index++)
        {
            if (_saved[index].TryCapture(world, handle, now, out var data))
            {
                builder.Add(new ModuleSaveSection(_saved[index].Name, ModuleSaveSection.FirstVersion, data));
            }
        }

        return builder.Count == 0 ? ImmutableArray<ModuleSaveSection>.Empty : builder.ToImmutable();
    }

    /// <summary>Restores one saved component section onto an entity.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to restore onto.</param>
    /// <param name="now">The current tick.</param>
    /// <param name="name">The section name, which is the component name.</param>
    /// <param name="data">The serialized section payload.</param>
    /// <returns>
    /// <see langword="true"/> when a registered saved component accepted the section; <see langword="false"/>
    /// when no registered component owns that name or the payload is not readable as that component.
    /// </returns>
    /// <remarks>
    /// A name with no registered component is an unknown section: it is left untouched in the durable
    /// state so removing a module never destroys its data.
    /// </remarks>
    public bool TryRestoreSaved(World world, EntityHandle handle, Tick now, string name, string data)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(data);
        return _savedByName.TryGetValue(name, out var saved) && saved.TryRestore(world, handle, now, data);
    }

    /// <summary>Returns <see langword="true"/> when a saved component is registered under a name.</summary>
    /// <param name="name">The component name, such as <c>mygame.mining</c>.</param>
    /// <returns><see langword="true"/> when a saved component owns the name.</returns>
    public bool HasSaved(string name) => _savedByName.ContainsKey(name);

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
        _saved.Clear();
        _savedByName.Clear();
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
