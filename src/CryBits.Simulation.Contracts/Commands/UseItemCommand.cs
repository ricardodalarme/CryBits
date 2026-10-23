using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to use the item held in one inventory slot.
/// </summary>
/// <remarks>
/// Whether the slot holds a usable item, and whether the entity may use it now, is decided by the
/// inventory and item systems. Only the slot range is validated here.
/// </remarks>
public readonly record struct UseItemCommand
{
    /// <summary>Creates a use-item request.</summary>
    /// <param name="actor">The entity that uses the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to use.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="inventorySlot"/> is outside
    /// <see cref="InventoryState.Capacity"/>.
    /// </exception>
    public UseItemCommand(EntityHandle actor, uint sequence, int inventorySlot)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(inventorySlot, InventoryState.Capacity, nameof(inventorySlot));

        Actor = actor;
        Sequence = sequence;
        InventorySlot = inventorySlot;
    }

    /// <summary>Gets the entity that uses the item.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the zero-based inventory slot to use.</summary>
    public int InventorySlot { get; }
}
