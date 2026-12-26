using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>A request to bind the item of an inventory slot to a hotbar position, or to clear it.</summary>
public readonly record struct BindHotbarCommand
{
    /// <summary>The inventory slot value that clears the position.</summary>
    public const int Clear = -1;

    /// <summary>Creates the request.</summary>
    /// <param name="actor">The entity that asks.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="hotbarSlot">The hotbar position.</param>
    /// <param name="inventorySlot">The inventory slot whose item is bound, or <see cref="Clear"/>.</param>
    /// <exception cref="CommandValidationException">The sequence, actor, or a slot is not valid.</exception>
    public BindHotbarCommand(EntityHandle actor, uint sequence, int hotbarSlot, int inventorySlot)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(hotbarSlot, HotbarState.Capacity, nameof(hotbarSlot));
        if (inventorySlot != Clear)
        {
            CommandGuard.Slot(inventorySlot, InventoryState.Capacity, nameof(inventorySlot));
        }

        Actor = actor;
        Sequence = sequence;
        HotbarSlot = hotbarSlot;
        InventorySlot = inventorySlot;
    }

    /// <summary>Gets the entity that asks.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the hotbar position.</summary>
    public int HotbarSlot { get; }

    /// <summary>Gets the inventory slot whose item is bound, or <see cref="Clear"/>.</summary>
    public int InventorySlot { get; }
}
