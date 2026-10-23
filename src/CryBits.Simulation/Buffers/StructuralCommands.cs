using CryBits.Core.Ids;

namespace CryBits.Simulation.Buffers;

/// <summary>
/// The kind of a structural command, in the order the buffer applies them.
/// </summary>
public enum StructuralCommandKind : byte
{
    /// <summary>Creates an entity with a deterministic key.</summary>
    Spawn = 0,

    /// <summary>Destroys a live entity and removes every component.</summary>
    Destroy = 1,

    /// <summary>Adds a component value to a live entity.</summary>
    AddComponent = 2,

    /// <summary>Removes a component from a live entity by its stable identity.</summary>
    RemoveComponent = 3,
}

/// <summary>
/// A request to create an entity with a deterministic key at the next phase boundary.
/// </summary>
/// <param name="Key">The stable identity to assign. It must not be empty.</param>
public readonly record struct SpawnEntityCommand(EntityKey Key);

/// <summary>
/// A request to destroy a live entity at the next phase boundary.
/// </summary>
/// <param name="Handle">The zone-local handle of the entity. A dead handle is rejected, not thrown.</param>
public readonly record struct DestroyEntityCommand(EntityHandle Handle);

/// <summary>
/// A request to add a component value to a live entity at the next phase boundary.
/// </summary>
/// <typeparam name="T">The unmanaged component type.</typeparam>
/// <param name="Handle">The zone-local handle of the entity. A dead handle is rejected, not thrown.</param>
/// <param name="Value">The initial component value.</param>
public readonly record struct AddComponentCommand<T>(EntityHandle Handle, T Value)
    where T : unmanaged;

/// <summary>
/// A request to remove a component from a live entity at the next phase boundary.
/// </summary>
/// <remarks>
/// The command carries the stable component identity rather than the component type, so a caller that
/// only knows the identity, such as a replication or content path, can still issue the removal.
/// </remarks>
/// <param name="Handle">The zone-local handle of the entity. A dead handle is rejected, not thrown.</param>
/// <param name="ComponentId">The stable component identity, from 1 to 255 inclusive.</param>
public readonly record struct RemoveComponentCommand(EntityHandle Handle, ushort ComponentId);
