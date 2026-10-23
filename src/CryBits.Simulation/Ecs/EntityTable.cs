using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// Owns the generational entity slots, their stable keys, flags, and component signatures.
/// </summary>
/// <remarks>
/// <para>
/// A slot index is reused after destruction, but the generation is incremented first, so a stale
/// <see cref="EntityHandle"/> never resolves to the entity that later occupies the same slot.
/// Generation <c>1</c> is the first generation; a fresh slot starts there.
/// </para>
/// <para>
/// Slot 0 is a normal, valid slot. <see cref="EntityHandle.None"/> is the only "no entity" value.
/// When the generation of a slot would overflow, the slot is retired instead of wrapping: it is left
/// out of the free list and never handed out again.
/// </para>
/// <para>
/// The table never exposes its mutable arrays. Signatures are returned by value and can only be
/// changed through <see cref="AddToSignature"/> and <see cref="RemoveFromSignature"/>, which are
/// assembly-internal so that <see cref="World"/> is the only mutation entry point.
/// </para>
/// </remarks>
public sealed class EntityTable
{
    private const int MinimumCapacity = 4;
    private const uint FirstGeneration = 1;

    private uint[] _generations;
    private EntityKey[] _keys;
    private BitSet256[] _signatures;
    private EntityFlags[] _flags;
    private int[] _freeList;
    private int _freeCount;
    private int _capacity;
    private int _aliveCount;

    /// <summary>Initializes an empty table.</summary>
    public EntityTable()
    {
        _generations = [];
        _keys = [];
        _signatures = [];
        _flags = [];
        _freeList = [];
    }

    /// <summary>The number of allocated slots, alive or free. Retired slots are included.</summary>
    public int Capacity => _capacity;

    /// <summary>The number of live entities.</summary>
    public int AliveCount => _aliveCount;

    /// <summary>Creates an entity in a free slot, or in a new slot when the free list is empty.</summary>
    /// <param name="key">The stable identity to assign to the entity.</param>
    /// <returns>The generational handle of the new entity.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is <see cref="EntityKey.Empty"/>.</exception>
    /// <remarks>Internal on purpose: entities are created through <see cref="World.Create"/>.</remarks>
    internal EntityHandle Create(EntityKey key)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("An entity key must not be empty.", nameof(key));
        }

        int index;
        if (_freeCount > 0)
        {
            index = _freeList[--_freeCount];
        }
        else
        {
            index = _capacity;
            EnsureSlotCapacity(index + 1);
            _capacity = index + 1;
            _generations[index] = FirstGeneration;
        }

        _keys[index] = key;
        _signatures[index] = default;
        _flags[index] = EntityFlags.Alive;
        _aliveCount++;

        return new EntityHandle((uint)index, _generations[index]);
    }

    /// <summary>Destroys the entity behind a handle and frees or retires its slot.</summary>
    /// <param name="handle">The handle to destroy.</param>
    /// <returns><see langword="true"/> when the handle was alive and has been destroyed.</returns>
    /// <remarks>
    /// The caller is responsible for removing components before destroying the entity; a stale or
    /// already-destroyed handle returns <see langword="false"/> and changes nothing. Internal on
    /// purpose: entities are destroyed through <see cref="World.Destroy"/>.
    /// </remarks>
    internal bool Destroy(EntityHandle handle)
    {
        if (!TryResolve(handle, out var index))
        {
            return false;
        }

        _flags[index] = EntityFlags.None;
        _signatures[index] = default;
        _keys[index] = EntityKey.Empty;
        _aliveCount--;

        if (_generations[index] == uint.MaxValue)
        {
            // Retire the slot: every later generation value would wrap and alias an old handle.
            _generations[index] = uint.MaxValue;
            return true;
        }

        _generations[index]++;
        PushFree(index);
        return true;
    }

    /// <summary>Determines whether a handle refers to a live entity.</summary>
    /// <param name="handle">The handle to test.</param>
    /// <returns><see langword="true"/> when the slot is alive and the generation matches.</returns>
    public bool IsAlive(EntityHandle handle) => TryResolve(handle, out _);

    /// <summary>Gets the stable key of a live entity.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns>The key supplied when the entity was created.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is stale or dead.</exception>
    public EntityKey Key(EntityHandle handle) => _keys[Resolve(handle)];

    /// <summary>Gets the lifecycle flags of a live entity.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns>The current flags, including <see cref="EntityFlags.Alive"/>.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is stale or dead.</exception>
    public EntityFlags Flags(EntityHandle handle) => _flags[Resolve(handle)];

    /// <summary>Gets a copy of the component signature of a live entity.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <returns>The signature bitset, by value. Mutating the copy does not affect the table.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is stale or dead.</exception>
    public BitSet256 Signature(EntityHandle handle) => _signatures[Resolve(handle)];

    /// <summary>Sets the signature bit of a component on a live entity.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <param name="componentId">The component identity, from 1 to 255 inclusive.</param>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is stale or dead.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="componentId"/> is 0 or 256 or greater.</exception>
    internal void AddToSignature(EntityHandle handle, ushort componentId)
    {
        var index = Resolve(handle);
        ValidateComponentId(componentId);
        _signatures[index].Set(componentId);
    }

    /// <summary>Clears the signature bit of a component on a live entity.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <param name="componentId">The component identity, from 1 to 255 inclusive.</param>
    /// <exception cref="InvalidOperationException"><paramref name="handle"/> is stale or dead.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="componentId"/> is 0 or 256 or greater.</exception>
    internal void RemoveFromSignature(EntityHandle handle, ushort componentId)
    {
        var index = Resolve(handle);
        ValidateComponentId(componentId);
        _signatures[index].Clear(componentId);
    }

    /// <summary>Tries to resolve a slot index to the handle of the entity that currently occupies it.</summary>
    /// <param name="entityIndex">The slot index to resolve.</param>
    /// <param name="handle">The current live handle, or <see cref="EntityHandle.None"/> when the slot is out of range, free, or retired.</param>
    /// <returns><see langword="true"/> when the slot holds a live entity.</returns>
    /// <remarks>
    /// This is the supported way for change-set consumers to turn a dirty slot index into a handle
    /// without guessing the generation. A slot index alone never authorizes a mutation.
    /// </remarks>
    public bool TryGetHandle(int entityIndex, out EntityHandle handle)
    {
        handle = EntityHandle.None;
        if ((uint)entityIndex >= (uint)_capacity)
        {
            return false;
        }

        if ((_flags[entityIndex] & EntityFlags.Alive) == 0)
        {
            return false;
        }

        handle = new EntityHandle((uint)entityIndex, _generations[entityIndex]);
        return true;
    }

    /// <summary>Creates an enumerator over the live entities in ascending slot order.</summary>
    /// <returns>A struct enumerator that yields live handles.</returns>
    /// <remarks>
    /// Order is a function of slot indices only, so it is independent of insertion and removal
    /// history. Retired and free slots are skipped.
    /// </remarks>
    public EntityEnumerator Alive() => new(this);

    /// <summary>Resolves a handle to its slot index or throws.</summary>
    private int Resolve(EntityHandle handle)
    {
        if (!TryResolve(handle, out var index))
        {
            throw new InvalidOperationException($"The entity handle {handle} does not refer to a live entity.");
        }

        return index;
    }

    /// <summary>Resolves a handle to its slot index, validating bounds, liveness, and generation.</summary>
    private bool TryResolve(EntityHandle handle, out int index)
    {
        index = -1;
        if (handle.IsNone || handle.Index >= (uint)_capacity)
        {
            return false;
        }

        var slot = (int)handle.Index;
        if ((_flags[slot] & EntityFlags.Alive) == 0 || _generations[slot] != handle.Generation)
        {
            return false;
        }

        index = slot;
        return true;
    }

    /// <summary>Grows every slot array so that <paramref name="required"/> slots fit.</summary>
    private void EnsureSlotCapacity(int required)
    {
        if (required <= _generations.Length)
        {
            return;
        }

        if (required > Array.MaxLength)
        {
            throw new InvalidOperationException("The entity table has reached the maximum array length.");
        }

        var capacity = Math.Max(MinimumCapacity, _generations.Length);
        while (capacity < required)
        {
            capacity = (int)Math.Min((long)capacity * 2, Array.MaxLength);
        }

        Array.Resize(ref _generations, capacity);
        Array.Resize(ref _keys, capacity);
        Array.Resize(ref _signatures, capacity);
        Array.Resize(ref _flags, capacity);
    }

    /// <summary>Pushes a slot index onto the free list.</summary>
    private void PushFree(int index)
    {
        if (_freeCount == _freeList.Length)
        {
            var capacity = _freeList.Length == 0
                ? MinimumCapacity
                : (int)Math.Min((long)_freeList.Length * 2, Array.MaxLength);
            Array.Resize(ref _freeList, capacity);
        }

        _freeList[_freeCount++] = index;
    }

    /// <summary>Rejects the reserved component id zero and ids beyond the signature bitset.</summary>
    private static void ValidateComponentId(ushort componentId)
    {
        if (componentId == 0 || componentId >= BitSet256.Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(componentId),
                componentId,
                $"The component id must be between 1 and {BitSet256.Capacity - 1}.");
        }
    }

    /// <summary>
    /// Enumerates the live entities of a table in ascending slot order.
    /// </summary>
    /// <remarks>
    /// The enumerator reads the table as it advances. Structural changes during enumeration are not
    /// supported; collect handles first when the loop mutates the table.
    /// </remarks>
    public struct EntityEnumerator
    {
        private readonly EntityTable _table;
        private int _next;

        internal EntityEnumerator(EntityTable table)
        {
            _table = table;
            _next = 0;
            Current = EntityHandle.None;
        }

        /// <summary>The current live handle, or <see cref="EntityHandle.None"/> outside the sequence.</summary>
        public EntityHandle Current { get; private set; }

        /// <summary>Returns this enumerator so that <c>foreach</c> can drive it directly.</summary>
        /// <returns>A copy of this enumerator positioned before the first slot.</returns>
        public EntityEnumerator GetEnumerator() => this;

        /// <summary>Advances to the next live slot.</summary>
        /// <returns><see langword="true"/> when another live entity was found.</returns>
        public bool MoveNext()
        {
            var capacity = _table._capacity;
            var flags = _table._flags;
            var generations = _table._generations;

            while (_next < capacity)
            {
                var index = _next++;
                if ((flags[index] & EntityFlags.Alive) == 0)
                {
                    continue;
                }

                Current = new EntityHandle((uint)index, generations[index]);
                return true;
            }

            Current = EntityHandle.None;
            return false;
        }
    }
}
