using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using System.Runtime.InteropServices;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using SpawnComponent = CryBits.Simulation.Contracts.Components.Spawn;

namespace CryBits.Simulation.Buffers;

/// <summary>
/// A typed, deterministic queue of structural changes applied at a phase boundary.
/// </summary>
/// <remarks>
/// <para>
/// Structural changes are commands, not direct mutations: spawning, destroying, adding a component, and
/// removing a component are all recorded here and applied by the scheduler between phases. A system that
/// iterates a query therefore never sees the entity set change under it, and the order of the changes is
/// the order the systems emitted them.
/// </para>
/// <para>
/// Insertion order is preserved across all four kinds by one ordered entry log; the payloads live in typed
/// lists per kind and per component type, so no command is boxed and the buffer holds no closure or
/// delegate. Components are added and removed through <see cref="World"/>, so signatures, revisions, and
/// change tracking stay correct.
/// </para>
/// <para>
/// Applying a command can fail: the handle may be stale, the entity may already own the component, or the
/// component id may be unknown. A failure is recorded as a <see cref="StructuralCommandRejected"/> fact
/// and the batch continues; it never throws and never aborts the tick.
/// </para>
/// <para>
/// Remove-by-identity resolves the component type through the published component catalog
/// (<see cref="ComponentSchemaCatalog"/>). A world that registers a component outside that catalog can be
/// added through <see cref="AddComponent{T}"/> but not removed through
/// <see cref="RemoveComponent(in RemoveComponentCommand)"/>; such a command is recorded as
/// <see cref="StructuralCommandRejectionReason.UnsupportedComponent"/>.
/// </para>
/// </remarks>
public sealed class StructuralCommandBuffer
{
    private readonly List<Entry> _order = [];
    private readonly List<SpawnEntityCommand> _spawns = [];
    private readonly List<DestroyEntityCommand> _destroys = [];
    private readonly List<RemoveComponentCommand> _removals = [];
    private readonly Dictionary<Type, IAddStore> _addStores = [];
    private readonly List<IAddStore> _addOrder = [];
    private readonly Dictionary<ushort, IComponentRemover> _removers;
    private readonly List<StructuralCommandRejected> _rejections = [];

    /// <summary>Initializes an empty structural command buffer.</summary>
    public StructuralCommandBuffer()
    {
        _removers = new Dictionary<ushort, IComponentRemover>(16)
        {
            [ComponentId.Position] = new ComponentRemover<Position>(),
            [ComponentId.Movement] = new ComponentRemover<MovementComponent>(),
            [ComponentId.Vitals] = new ComponentRemover<Vitals>(),
            [ComponentId.Appearance] = new ComponentRemover<Appearance>(),
            [ComponentId.PlayerProfile] = new ComponentRemover<PlayerProfile>(),
            [ComponentId.NpcState] = new ComponentRemover<NpcState>(),
            [ComponentId.PathFollow] = new ComponentRemover<PathFollow>(),
            [ComponentId.Aggro] = new ComponentRemover<Aggro>(),
            [ComponentId.Combat] = new ComponentRemover<Combat>(),
            [ComponentId.Progression] = new ComponentRemover<Progression>(),
            [ComponentId.Spawn] = new ComponentRemover<SpawnComponent>(),
            [ComponentId.ZoneTransfer] = new ComponentRemover<ZoneTransfer>(),
            [ComponentId.Inventory] = new ComponentRemover<InventoryState>(),
            [ComponentId.Equipment] = new ComponentRemover<EquipmentState>(),
            [ComponentId.Hotbar] = new ComponentRemover<HotbarState>(),
            [ComponentId.ShopSession] = new ComponentRemover<ShopSession>(),
        };
    }

    /// <summary>The number of pending structural commands across every kind.</summary>
    public int Count { get; private set; }

    /// <summary>The rejections recorded by the most recent <see cref="Apply"/> call, in command order.</summary>
    /// <remarks>
    /// The list is cleared at the start of every apply, so a host that drains rejections after each
    /// boundary observes exactly the failures of that boundary. It is never sorted: the sequence numbers
    /// already describe the batch order.
    /// </remarks>
    public ReadOnlySpan<StructuralCommandRejected> Rejections =>
        CollectionsMarshal.AsSpan(_rejections);

    /// <summary>Queues the creation of an entity.</summary>
    /// <param name="command">The spawn request.</param>
    public void Spawn(in SpawnEntityCommand command)
    {
        _order.Add(new Entry(StructuralCommandKind.Spawn, 0, _spawns.Count));
        _spawns.Add(command);
        Count++;
    }

    /// <summary>Queues the destruction of an entity.</summary>
    /// <param name="command">The destroy request.</param>
    public void Destroy(in DestroyEntityCommand command)
    {
        _order.Add(new Entry(StructuralCommandKind.Destroy, 0, _destroys.Count));
        _destroys.Add(command);
        Count++;
    }

    /// <summary>Queues the addition of a component to an entity.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="command">The add request.</param>
    public void AddComponent<T>(in AddComponentCommand<T> command)
        where T : unmanaged
    {
        if (!_addStores.TryGetValue(typeof(T), out var store))
        {
            store = new AddStore<T>();
            _addStores.Add(typeof(T), store);
            _addOrder.Add(store);
        }

        var typed = (AddStore<T>)store;
        _order.Add(new Entry(StructuralCommandKind.AddComponent, _addOrder.Count - 1, typed.Values.Count));
        typed.Values.Add(command);
        Count++;
    }

    /// <summary>Queues the removal of a component from an entity.</summary>
    /// <param name="command">The remove request.</param>
    public void RemoveComponent(in RemoveComponentCommand command)
    {
        _order.Add(new Entry(StructuralCommandKind.RemoveComponent, 0, _removals.Count));
        _removals.Add(command);
        Count++;
    }

    /// <summary>Applies every pending command to the world, in insertion order, and drains the buffer.</summary>
    /// <param name="world">The world the commands mutate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The batch is applied command by command, so a later command observes the effect of an earlier one:
    /// a spawn is visible to the next command, and a handle destroyed earlier in the batch is dead for
    /// every later command. Failures are recorded in <see cref="Rejections"/> and the batch continues.
    /// </para>
    /// <para>
    /// The buffer is drained whatever the outcome, so a command can never be applied twice and an
    /// undrained batch can never leak into the next tick. A host that aborts a tick before the boundary
    /// ran calls <see cref="Clear"/> instead.
    /// </para>
    /// <para>
    /// The apply is allocation-free once the typed lists are warm; it performs no LINQ, no reflection, and
    /// no dictionary iteration.
    /// </para>
    /// </remarks>
    public void Apply(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        _rejections.Clear();

        for (var i = 0; i < _order.Count; i++)
        {
            var entry = _order[i];

            switch (entry.Kind)
            {
                case StructuralCommandKind.Spawn:
                    ApplySpawn(world, _spawns[entry.Item], i);
                    break;

                case StructuralCommandKind.Destroy:
                    ApplyDestroy(world, _destroys[entry.Item], i);
                    break;

                case StructuralCommandKind.AddComponent:
                    ApplyAdd(world, _addOrder[entry.Store], entry.Item, i);
                    break;

                case StructuralCommandKind.RemoveComponent:
                    ApplyRemove(world, _removals[entry.Item], i);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"The structural command kind {entry.Kind} is not defined.");
            }
        }

        Drain();
    }

    /// <summary>Discards every pending command and every recorded rejection.</summary>
    /// <remarks>
    /// This is the abort path: the commands of a tick that will not complete must not be applied at the
    /// next boundary.
    /// </remarks>
    public void Clear()
    {
        Drain();
        _rejections.Clear();
    }

    /// <summary>Applies one spawn command.</summary>
    private void ApplySpawn(World world, SpawnEntityCommand command, int sequence)
    {
        if (command.Key.IsEmpty)
        {
            Reject(
                StructuralCommandKind.Spawn,
                EntityHandle.None,
                command.Key,
                0,
                StructuralCommandRejectionReason.EmptyKey,
                sequence);
            return;
        }

        _ = world.Create(command.Key);
    }

    /// <summary>Applies one destroy command.</summary>
    private void ApplyDestroy(World world, DestroyEntityCommand command, int sequence)
    {
        if (!world.Entities.IsAlive(command.Handle))
        {
            Reject(
                StructuralCommandKind.Destroy,
                command.Handle,
                EntityKey.Empty,
                0,
                StructuralCommandRejectionReason.DeadEntity,
                sequence);
            return;
        }

        _ = world.Destroy(command.Handle);
    }

    /// <summary>Applies one typed add-component command.</summary>
    private void ApplyAdd(World world, IAddStore store, int item, int sequence)
    {
        var handle = store.HandleAt(item);
        if (!world.Entities.IsAlive(handle))
        {
            Reject(
                StructuralCommandKind.AddComponent,
                handle,
                EntityKey.Empty,
                0,
                StructuralCommandRejectionReason.DeadEntity,
                sequence);
            return;
        }

        var reason = store.Apply(world, item);
        if (reason != StructuralCommandRejectionReason.None)
        {
            Reject(
                StructuralCommandKind.AddComponent,
                handle,
                EntityKey.Empty,
                store.ComponentId(world),
                reason,
                sequence);
        }
    }

    /// <summary>Applies one remove-component command.</summary>
    private void ApplyRemove(World world, RemoveComponentCommand command, int sequence)
    {
        if (!world.Entities.IsAlive(command.Handle))
        {
            Reject(
                StructuralCommandKind.RemoveComponent,
                command.Handle,
                EntityKey.Empty,
                command.ComponentId,
                StructuralCommandRejectionReason.DeadEntity,
                sequence);
            return;
        }

        if (!_removers.TryGetValue(command.ComponentId, out var remover))
        {
            Reject(
                StructuralCommandKind.RemoveComponent,
                command.Handle,
                EntityKey.Empty,
                command.ComponentId,
                StructuralCommandRejectionReason.UnsupportedComponent,
                sequence);
            return;
        }

        var reason = remover.Apply(world, command.Handle);
        if (reason != StructuralCommandRejectionReason.None)
        {
            Reject(
                StructuralCommandKind.RemoveComponent,
                command.Handle,
                EntityKey.Empty,
                command.ComponentId,
                reason,
                sequence);
        }
    }

    /// <summary>Records one rejection fact.</summary>
    private void Reject(
        StructuralCommandKind kind,
        EntityHandle handle,
        EntityKey key,
        ushort componentId,
        StructuralCommandRejectionReason reason,
        int sequence) =>
        _rejections.Add(new StructuralCommandRejected(kind, handle, key, componentId, reason, sequence));

    /// <summary>Empties the pending batch while keeping the typed lists allocated.</summary>
    private void Drain()
    {
        _order.Clear();
        _spawns.Clear();
        _destroys.Clear();
        _removals.Clear();

        for (var i = 0; i < _addOrder.Count; i++)
        {
            _addOrder[i].ClearValues();
        }

        Count = 0;
    }

    /// <summary>One position in the cross-kind insertion log.</summary>
    /// <param name="Kind">The kind of command at this position.</param>
    /// <param name="Store">The typed add store of the command, or zero for the other kinds.</param>
    /// <param name="Item">The position of the payload inside its typed list.</param>
    private readonly record struct Entry(StructuralCommandKind Kind, int Store, int Item);

    /// <summary>The non-generic view of one typed add-component list.</summary>
    private interface IAddStore
    {
        /// <summary>Gets the stable identity the world registered for the component type.</summary>
        /// <param name="world">The world whose registry supplies the identity.</param>
        /// <returns>The component identity, or zero when the type is not registered.</returns>
        ushort ComponentId(World world);

        /// <summary>Gets the entity handle of one staged command.</summary>
        /// <param name="item">The position inside the typed list.</param>
        /// <returns>The handle the command addresses.</returns>
        EntityHandle HandleAt(int item);

        /// <summary>Applies one staged command to the world.</summary>
        /// <param name="world">The world the command mutates.</param>
        /// <param name="item">The position inside the typed list.</param>
        /// <returns><see cref="StructuralCommandRejectionReason.None"/> when the component was added.</returns>
        StructuralCommandRejectionReason Apply(World world, int item);

        /// <summary>Empties the typed list while keeping it allocated.</summary>
        void ClearValues();
    }

    /// <summary>The typed add-component list of one component type.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    private sealed class AddStore<T> : IAddStore
        where T : unmanaged
    {
        /// <summary>The staged commands, in insertion order.</summary>
        internal List<AddComponentCommand<T>> Values { get; } = [];

        /// <inheritdoc />
        public ushort ComponentId(World world) =>
            world.Components.TryGet<T>(out var column) ? column.Id : (ushort)0;

        /// <inheritdoc />
        public EntityHandle HandleAt(int item) => Values[item].Handle;

        /// <inheritdoc />
        public StructuralCommandRejectionReason Apply(World world, int item)
        {
            var command = Values[item];

            if (!world.Components.TryGet<T>(out _))
            {
                return StructuralCommandRejectionReason.UnknownComponent;
            }

            if (world.Has<T>(command.Handle))
            {
                return StructuralCommandRejectionReason.DuplicateComponent;
            }

            return world.Add(command.Handle, command.Value)
                ? StructuralCommandRejectionReason.None
                : StructuralCommandRejectionReason.DeadEntity;
        }

        /// <inheritdoc />
        public void ClearValues() => Values.Clear();
    }

    /// <summary>The non-generic removal route of one component type.</summary>
    private interface IComponentRemover
    {
        /// <summary>Removes the component from a live entity through the world write API.</summary>
        /// <param name="world">The world the removal mutates.</param>
        /// <param name="handle">The live handle of the entity.</param>
        /// <returns><see cref="StructuralCommandRejectionReason.None"/> when the component was removed.</returns>
        StructuralCommandRejectionReason Apply(World world, EntityHandle handle);
    }

    /// <summary>The removal route of one component type.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    private sealed class ComponentRemover<T> : IComponentRemover
        where T : unmanaged
    {
        /// <inheritdoc />
        public StructuralCommandRejectionReason Apply(World world, EntityHandle handle)
        {
            if (!world.Components.TryGet<T>(out _))
            {
                return StructuralCommandRejectionReason.UnknownComponent;
            }

            if (!world.Has<T>(handle))
            {
                return StructuralCommandRejectionReason.MissingComponent;
            }

            return world.Remove<T>(handle)
                ? StructuralCommandRejectionReason.None
                : StructuralCommandRejectionReason.MissingComponent;
        }
    }
}
