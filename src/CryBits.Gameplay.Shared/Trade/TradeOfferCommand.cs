using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// A request to add part of one inventory stack to the actor's side of a trade.
/// </summary>
/// <remarks>
/// The trade system reserves the offered slots at offer time, so an offered stack cannot also be used,
/// dropped, sold, equipped, or offered again. A rejected offer leaves the reservation unchanged.
/// </remarks>
public readonly record struct TradeOfferCommand
{
    /// <summary>Creates a trade offer request.</summary>
    /// <param name="actor">The player that offers the items.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The other participant; must be a concrete handle.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to offer from.</param>
    /// <param name="amount">The number of items to offer; must be positive.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="inventorySlot"/> is outside
    /// <see cref="InventoryState.Capacity"/>, or <paramref name="amount"/> is zero or negative.
    /// </exception>
    public TradeOfferCommand(EntityHandle actor, uint sequence, EntityHandle target, int inventorySlot, int amount)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));
        CommandGuard.Slot(inventorySlot, InventoryState.Capacity, nameof(inventorySlot));
        CommandGuard.Amount(amount, nameof(amount));

        Actor = actor;
        Sequence = sequence;
        Target = target;
        InventorySlot = inventorySlot;
        Amount = amount;
    }

    /// <summary>Gets the player that offers the items.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the other participant.</summary>
    public EntityHandle Target { get; }

    /// <summary>Gets the zero-based inventory slot to offer from.</summary>
    public int InventorySlot { get; }

    /// <summary>Gets the number of items to offer.</summary>
    public int Amount { get; }
}
