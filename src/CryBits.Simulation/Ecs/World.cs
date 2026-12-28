using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The authoritative entity, component, and change-tracking container of one simulation zone.
/// </summary>
/// <remarks>
/// <para>
/// The world owns the entity table, the component registry, and the current tick's change set. Every
/// mutation goes through this type: entity creation and destruction, component add and remove, and
/// scoped component writes. Nothing here exposes a mutable component column or array.
/// </para>
/// <para>
/// Component storage is explicit: a component type must be registered with a stable id before it can
/// be added to an entity. The world does not reflect over assemblies.
/// </para>
/// </remarks>
public sealed class World
{
#pragma warning disable IDE0032 // Public get-only properties must stay read-only in reflection.
    private ulong _revision;
    private Tick _tick;
#pragma warning restore IDE0032

    /// <summary>Initializes a world at <see cref="Tick.Zero"/>.</summary>
    public World()
        : this(Tick.Zero) { }

    /// <summary>Initializes a world at a specific simulation tick.</summary>
    /// <param name="tick">The tick the world starts at.</param>
    public World(Tick tick)
    {
        _tick = tick;
        Entities = new EntityTable();
        Components = new ComponentRegistry();
        Changes = new ChangeSet();
    }

    private readonly Dictionary<Type, object> _shared = [];

    /// <summary>Gives the world a value every system of its zone can read, such as a game's handlers.</summary>
    /// <param name="value">The value, one per type. It is not saved or replicated.</param>
    public void Share<T>(T value)
        where T : class => _shared[typeof(T)] = value;

    /// <summary>The value shared for <typeparamref name="T"/>, or <see langword="null"/>.</summary>
    public T? Shared<T>()
        where T : class => _shared.TryGetValue(typeof(T), out var value) ? (T)value : null;

    /// <summary>Set by the scheduler while a system with enforced writes runs.</summary>
    internal WriteGuard? Guard { get; set; }

    /// <summary>The entity table that owns slots, generations, and signatures.</summary>
    public EntityTable Entities { get; }

    /// <summary>The explicit component registry of this world.</summary>
    public ComponentRegistry Components { get; }

    /// <summary>The change set of the current tick.</summary>
    public ChangeSet Changes { get; }

    /// <summary>The global revision, bumped by every component write.</summary>
    public ulong Revision => _revision;

    /// <summary>The simulation tick this world represents.</summary>
    public Tick Tick => _tick;

    /// <summary>Creates an entity with an explicit deterministic key and records a spawn.</summary>
    /// <param name="key">The deterministic identity to assign. Authoritative spawners pass an explicit key.</param>
    /// <returns>The handle of the new entity.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is <see cref="EntityKey.Empty"/>.</exception>
    public EntityHandle Create(EntityKey key)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("An entity key must not be empty.", nameof(key));
        }

        return CreateCore(key);
    }

    /// <summary>Copies one entity, with its key and every component, into another zone's world.</summary>
    /// <param name="handle">The live entity to copy.</param>
    /// <param name="target">The world that receives the copy; it must register the same components.</param>
    /// <returns>The handle of the copy. The source is left alone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="handle"/> is not alive, the target already holds an entity with the same key, the
    /// target's component registry does not match this world's, or a component add failed mid-copy. The
    /// partial copy, its components, the structural changes it recorded, and any revision it bumped are
    /// rolled back before the exception leaves this method.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Every validation runs before the target is mutated, so a dead source, duplicate key, or registry
    /// mismatch leaves the target world untouched. If an add still fails mid-copy, the copy is removed with
    /// <see cref="RollbackSpawn"/>: its components and dirty mask are dropped, its structural changes and
    /// revision are restored, so no live entity, component, change, or revision bump survives the refusal.
    /// </para>
    /// <para>
    /// The target entity table keeps the slot it allocated for the rolled-back copy: a later create may
    /// reuse that slot with the next generation. That is not observable as live state or as a change record,
    /// but the rollback is not a time-travel of the slot allocator.
    /// </para>
    /// <para>
    /// A successful copy is added with its spawn and component additions recorded in the target's change
    /// set, as any other spawn is.
    /// </para>
    /// </remarks>
    public EntityHandle CopyTo(EntityHandle handle, World target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!Entities.IsAlive(handle))
        {
            throw new InvalidOperationException($"The entity {handle} is not alive.");
        }

        var key = Entities.Key(handle);

        foreach (var existing in target.Entities.Alive())
        {
            if (target.Entities.Key(existing).Equals(key))
            {
                throw new InvalidOperationException($"The target world already holds an entity with key {key}.");
            }
        }

        if (target.Components.All.Count != Components.All.Count)
        {
            throw new InvalidOperationException(
                "The target world does not register the same component set as this world."
            );
        }

        foreach (var column in Components.All)
        {
            if (
                !target.Components.TryGet(column.Id, out var targetColumn)
                || targetColumn.ComponentType != column.ComponentType
            )
            {
                throw new InvalidOperationException(
                    $"The target world does not register component {column.ComponentType.Name} with id {column.Id}."
                );
            }
        }

        var structuralStart = target.Changes.StructuralChanges.Length;
        var revisionStart = target.Revision;
        var copy = target.Create(key);
        try
        {
            foreach (var column in Components.All)
            {
                if (column.Has(handle))
                {
                    ((IComponentColumnMutator)column).CopyTo(handle, target, copy);
                }
            }

            return copy;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Fail cleanly: a copy that could not add every component must not leave a half-built entity,
            // a structural change entry, or a bumped revision for an entity that no longer exists.
            target.RollbackSpawn(copy, structuralStart, revisionStart);
            throw;
        }
    }

    /// <summary>
    /// Drops from every <see cref="IPlaceBound{TSelf}"/> component of an entity what belonged to the place it
    /// was carried away from.
    /// </summary>
    /// <param name="handle">The entity that arrived somewhere else.</param>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is not alive.</exception>
    public void MoveToNewPlace(EntityHandle handle)
    {
        if (!Entities.IsAlive(handle))
        {
            throw new InvalidOperationException($"The entity {handle} is not alive.");
        }

        foreach (var column in Components.All)
        {
            ((IComponentColumnMutator)column).MoveToNewPlace(this, handle);
        }
    }

    /// <summary>
    /// Reverts an entity spawned earlier in the current change window, restoring the structural change
    /// count and world revision recorded before the spawn.
    /// </summary>
    /// <param name="handle">The handle of the entity to remove; it must still be alive.</param>
    /// <param name="structuralCount">
    /// The value of <see cref="ChangeSet.StructuralChanges"/>.Length captured immediately before the spawn.
    /// </param>
    /// <param name="revision">The value of <see cref="Revision"/> captured immediately before the spawn.</param>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is not alive.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="structuralCount"/> is negative or larger than the current structural change count.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Precondition:</b> the caller captured <paramref name="structuralCount"/> and
    /// <paramref name="revision"/> directly before creating the entity, made no other surviving structural
    /// or component-write changes in between, and is rolling back an entity it still owns. The entity's
    /// components and dirty mask are removed, structural changes recorded after
    /// <paramref name="structuralCount"/> are truncated, and the world revision is restored so a failed
    /// copy or spawn leaves no trace in the change set or revision.
    /// </para>
    /// <para>
    /// Every component present on the entity is checked against the current write guard exactly like
    /// <see cref="Destroy"/>; a rollback inside a system must declare the writes the removed copy owns.
    /// </para>
    /// </remarks>
    public void RollbackSpawn(EntityHandle handle, int structuralCount, ulong revision)
    {
        if (!Entities.IsAlive(handle))
        {
            throw new InvalidOperationException($"The spawned entity {handle} is not alive and cannot be rolled back.");
        }

        if (Guard is { } guard)
        {
            foreach (var column in Components.All)
            {
                if (column.Has(handle))
                {
                    guard.Check(column);
                }
            }
        }

        Components.RemoveAll(handle);
        _ = Entities.Destroy(handle);
        Changes.Forget((int)handle.Index);
        Changes.TruncateStructural(structuralCount);
        _revision = revision;
    }

    /// <summary>Creates an entity for an ingress that has no deterministic key yet.</summary>
    /// <returns>The handle of the new entity, with a fresh <see cref="EntityKey.New"/> identity.</returns>
    /// <remarks>
    /// Authoritative spawns pass an explicit key through <see cref="Create(EntityKey)"/>; this
    /// ingress-only factory keeps the non-deterministic key creation out of the simulation tick.
    /// </remarks>
    public EntityHandle CreateExternal() => CreateCore(EntityKey.New());

    /// <summary>Destroys an entity, removes every component, and records a despawn.</summary>
    /// <param name="handle">The handle to destroy.</param>
    /// <returns><see langword="true"/> when the handle was alive and has been destroyed.</returns>
    public bool Destroy(EntityHandle handle)
    {
        if (!Entities.IsAlive(handle))
        {
            return false;
        }

        // Destroying changes every component the entity has, so each must be a declared write.
        if (Guard is { } guard)
        {
            foreach (var column in Components.All)
            {
                if (column.Has(handle))
                {
                    guard.Check(column);
                }
            }
        }

        var key = Entities.Key(handle);
        Components.RemoveAll(handle);
        _ = Entities.Destroy(handle);
        Changes.Forget((int)handle.Index);
        Changes.MarkStructural(new StructuralChange(StructuralChangeKind.Despawned, handle, key, 0));
        return true;
    }

    /// <summary>Adds a component to a live entity and updates its signature.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="handle">The handle of the entity.</param>
    /// <param name="value">The initial component value.</param>
    /// <returns><see langword="true"/> when the component was added.</returns>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public bool Add<T>(EntityHandle handle, in T value)
        where T : unmanaged
    {
        var column = Components.Get<T>();
        Guard?.Check(column);
        if (!Entities.IsAlive(handle) || column.Has(handle))
        {
            return false;
        }

        column.Add(handle, value);
        Entities.AddToSignature(handle, column.Id);
        Changes.MarkStructural(
            new StructuralChange(StructuralChangeKind.ComponentAdded, handle, Entities.Key(handle), column.Id)
        );
        return true;
    }

    /// <summary>Removes a component from a live entity and updates its signature.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns><see langword="true"/> when the component was present and has been removed.</returns>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public bool Remove<T>(EntityHandle handle)
        where T : unmanaged
    {
        var column = Components.Get<T>();
        Guard?.Check(column);
        if (!Entities.IsAlive(handle) || !column.Remove(handle))
        {
            return false;
        }

        Entities.RemoveFromSignature(handle, column.Id);
        Changes.MarkStructural(
            new StructuralChange(StructuralChangeKind.ComponentRemoved, handle, Entities.Key(handle), column.Id)
        );
        return true;
    }

    /// <summary>Removes a component known only by its identity, for buffered structural commands.</summary>
    internal bool Remove(EntityHandle handle, ushort componentId, out bool registered)
    {
        registered = Components.TryGet(componentId, out var column);
        if (!registered || !Entities.IsAlive(handle) || !((IComponentColumnMutator)column!).RemoveOwner(handle))
        {
            return false;
        }

        Entities.RemoveFromSignature(handle, componentId);
        Changes.MarkStructural(
            new StructuralChange(StructuralChangeKind.ComponentRemoved, handle, Entities.Key(handle), componentId)
        );
        return true;
    }

    /// <summary>Determines whether a live entity owns a component.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns><see langword="true"/> when the entity is alive and owns the component.</returns>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public bool Has<T>(EntityHandle handle)
        where T : unmanaged
    {
        var column = Components.Get<T>();
        return Entities.IsAlive(handle) && column.Has(handle);
    }

    /// <summary>Reads a component without allowing mutation.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns>A read-only reference to the component value.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity is not alive or does not own the component.
    /// </exception>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public ref readonly T Read<T>(EntityHandle handle)
        where T : unmanaged
    {
        ThrowIfNotAlive(handle);
        return ref Components.Get<T>().Read(handle);
    }

    /// <summary>Opens a scoped write to a component that the entity already owns.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns>A scope that commits the write on disposal.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity is not alive or does not own the component.
    /// </exception>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public WriteScope<T> Write<T>(EntityHandle handle)
        where T : unmanaged
    {
        ThrowIfNotAlive(handle);
        var column = Components.Get<T>();
        Guard?.Check(column);
        var denseIndex = column.RequireDenseIndex(handle);
        var structuralVersion = column.StructuralVersion;
        return new WriteScope<T>(ref column.GetRef(handle), this, column, handle, denseIndex, structuralVersion);
    }

    /// <summary>Creates an ascending-slot query over entities that own one component.</summary>
    /// <typeparam name="T1">The required unmanaged component type.</typeparam>
    /// <returns>A struct enumerable that yields live handles.</returns>
    /// <exception cref="KeyNotFoundException">The component type is not registered.</exception>
    public QueryEnumerable<T1> Query<T1>()
        where T1 : unmanaged
    {
        return new QueryEnumerable<T1>(Entities, Components.Get<T1>());
    }

    /// <summary>Creates an ascending-slot query over entities that own both components.</summary>
    /// <typeparam name="T1">The first required unmanaged component type.</typeparam>
    /// <typeparam name="T2">The second required unmanaged component type.</typeparam>
    /// <returns>A struct enumerable that yields live handles.</returns>
    /// <exception cref="KeyNotFoundException">A component type is not registered.</exception>
    public QueryEnumerable<T1, T2> Query<T1, T2>()
        where T1 : unmanaged
        where T2 : unmanaged
    {
        return new QueryEnumerable<T1, T2>(Entities, Components.Get<T1>(), Components.Get<T2>());
    }

    /// <summary>Creates an ascending-slot query over entities that own all three components.</summary>
    /// <typeparam name="T1">The first required unmanaged component type.</typeparam>
    /// <typeparam name="T2">The second required unmanaged component type.</typeparam>
    /// <typeparam name="T3">The third required unmanaged component type.</typeparam>
    /// <returns>A struct enumerable that yields live handles.</returns>
    /// <exception cref="KeyNotFoundException">A component type is not registered.</exception>
    public QueryEnumerable<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        return new QueryEnumerable<T1, T2, T3>(
            Entities,
            Components.Get<T1>(),
            Components.Get<T2>(),
            Components.Get<T3>()
        );
    }

    /// <summary>Commits a scoped write: bumps revisions, sets the signature bit, and marks dirty.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="column">The column that was written.</param>
    /// <param name="handle">The handle of the entity.</param>
    internal void CommitWrite<T>(ComponentColumn<T> column, EntityHandle handle)
        where T : unmanaged
    {
        _revision++;
        column.SetRevision(handle, _revision);
        Entities.AddToSignature(handle, column.Id);
        Changes.Mark((int)handle.Index, column.Id);
    }

    /// <summary>Advances the world to a later simulation tick.</summary>
    /// <param name="tick">The tick that is about to be simulated.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tick"/> precedes <see cref="Tick"/>.</exception>
    /// <remarks>
    /// Internal so that the zone driver owns time while the public surface keeps <see cref="Tick"/>
    /// get-only. The tick never moves backwards.
    /// </remarks>
    internal void AdvanceTick(Tick tick)
    {
        if (tick.Value < _tick.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tick),
                tick.Value,
                $"The tick must not move backwards from {_tick.Value}."
            );
        }

        _tick = tick;
    }

    /// <summary>Creates an entity in a free or new slot and records the spawn.</summary>
    private EntityHandle CreateCore(EntityKey key)
    {
        var handle = Entities.Create(key);
        Changes.EnsureCapacity(Entities.Capacity);
        Changes.MarkStructural(new StructuralChange(StructuralChangeKind.Spawned, handle, key, 0));
        return handle;
    }

    /// <summary>Rejects operations on a handle that is stale, dead, or never existed.</summary>
    private void ThrowIfNotAlive(EntityHandle handle)
    {
        if (!Entities.IsAlive(handle))
        {
            throw new InvalidOperationException($"The entity {handle} is not alive.");
        }
    }
}
