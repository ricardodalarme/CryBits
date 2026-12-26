using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>
/// A request to drop part of one inventory stack on the ground.
/// </summary>
/// <remarks>
/// The inventory system clamps nothing: a slot that holds fewer items than the requested amount, or a
/// reserved slot, is rejected with a <c>CommandRejectedEvent</c>.
/// </remarks>
public readonly record struct DropItemCommand
{
    /// <summary>Creates a drop request.</summary>
    /// <param name="actor">The entity that drops the items.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to drop from.</param>
    /// <param name="amount">The number of items to drop; must be positive.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="inventorySlot"/> is outside
    /// <see cref="InventoryState.Capacity"/>, or <paramref name="amount"/> is zero or negative.
    /// </exception>
    public DropItemCommand(EntityHandle actor, uint sequence, int inventorySlot, int amount)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(inventorySlot, InventoryState.Capacity, nameof(inventorySlot));
        CommandGuard.Amount(amount, nameof(amount));

        Actor = actor;
        Sequence = sequence;
        InventorySlot = inventorySlot;
        Amount = amount;
    }

    /// <summary>Gets the entity that drops the items.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the zero-based inventory slot to drop from.</summary>
    public int InventorySlot { get; }

    /// <summary>Gets the number of items to drop.</summary>
    public int Amount { get; }
}
