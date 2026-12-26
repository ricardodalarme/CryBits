using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// A request to equip the item held in one inventory slot.
/// </summary>
/// <remarks>
/// The equipment system decides whether the item exists, whether the entity meets its requirements,
/// and which equipment slot it occupies. Only the slot range is validated here.
/// </remarks>
public readonly record struct EquipCommand
{
    /// <summary>Creates an equip request.</summary>
    /// <param name="actor">The entity that equips the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to equip from.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="inventorySlot"/> is outside
    /// <see cref="InventoryState.Capacity"/>.
    /// </exception>
    public EquipCommand(EntityHandle actor, uint sequence, int inventorySlot)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(inventorySlot, InventoryState.Capacity, nameof(inventorySlot));

        Actor = actor;
        Sequence = sequence;
        InventorySlot = inventorySlot;
    }

    /// <summary>Gets the entity that equips the item.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the zero-based inventory slot to equip from.</summary>
    public int InventorySlot { get; }
}
