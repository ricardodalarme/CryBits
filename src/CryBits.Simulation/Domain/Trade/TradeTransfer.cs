using CryBits.Simulation.Systems.Common;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using CryBits.Simulation.Systems.Inventory;

namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The owner-scoped inventory primitives of a trade commit.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="InventoryOperations"/> is deliberately reservation-aware: it skips a reserved slot for a stack
/// operation and rejects an operation that addresses one. A trade commit is the one caller that owns the
/// reservation it must cross, so it cannot use those helpers. This type is that owner-scoped primitive. It
/// is <see langword="internal"/> on purpose: it is reachable only from the trade registry, which is the only
/// component that knows the reservation it created for the exact slot it is moving.
/// </para>
/// <para>
/// <see cref="TryExtract"/> is the reservation-crossing half. It moves the offered amount out of the exact
/// offered slot and refuses a slot whose stack changed since the offer, so a commit can never move a
/// different item than the one both sides confirmed.
/// </para>
/// <para>
/// <see cref="TryDeposit"/> is the receiving half and stays reservation-aware: an incoming stack may stack
/// into an existing unreserved stack and may use an unreserved empty slot, but it never lands in a slot the
/// receiver itself offered. A receiver with no other room fails the deposit, and the commit then cancels
/// with the inventories unchanged instead of overwriting an offer.
/// </para>
/// <para>
/// Both halves are allocation-free and compute a complete next inventory before returning; a failure
/// returns the original value, which is what keeps item conservation mandatory on every path.
/// </para>
/// </remarks>
internal static class TradeTransfer
{
    /// <summary>Removes an offered amount from the exact slot the offer reserved.</summary>
    /// <param name="inventory">The inventory to remove from; it is never mutated.</param>
    /// <param name="slot">The zero-based inventory slot the offer reserved.</param>
    /// <param name="item">The item the offer named.</param>
    /// <param name="amount">The positive amount the offer named.</param>
    /// <param name="updated">The new inventory on success, or the original inventory on failure.</param>
    /// <returns><see langword="true"/> when the exact offered stack was available and removed.</returns>
    /// <remarks>
    /// The reservation check is intentionally absent: the caller passes only a slot it has already
    /// validated against its own offer list, and the item-and-amount check makes a changed slot fail closed.
    /// </remarks>
    internal static bool TryExtract(
        in InventoryState inventory,
        int slot,
        ContentId<ItemDefinition> item,
        int amount,
        out InventoryState updated)
    {
        updated = inventory;

        if ((uint)slot >= InventoryState.Capacity || item.IsEmpty || amount <= 0)
        {
            return false;
        }

        var stack = inventory.GetSlot(slot);
        if (stack.IsEmpty || !stack.Item.Equals(item) || stack.Amount < amount)
        {
            return false;
        }

        updated = stack.Amount == amount
            ? inventory.ClearSlot(slot)
            : inventory.WithAmount(slot, stack.Amount - amount);
        return true;
    }

    /// <summary>Adds one offered amount to the receiving inventory, respecting its own reservations.</summary>
    /// <typeparam name="TReservations">The reservation query type; a struct to avoid boxing on the tick.</typeparam>
    /// <param name="content">The pinned content snapshot that resolves the stack cap.</param>
    /// <param name="inventory">The receiver's inventory; it is never mutated.</param>
    /// <param name="item">The item to add.</param>
    /// <param name="amount">The positive amount to add.</param>
    /// <param name="reservations">The reservation query of the receiver's own pending offers.</param>
    /// <param name="owner">The durable identity of the receiver.</param>
    /// <param name="updated">The new inventory on success, or the original inventory on failure.</param>
    /// <returns><see langword="true"/> when the whole amount fit into unreserved slots.</returns>
    /// <remarks>
    /// The commit passes a query that excludes the trade being committed, because the receiver's own
    /// offered slots were already emptied inside the same plan. Every other session's reservations still
    /// apply, so an incoming stack never lands in a slot another trade reserved.
    /// </remarks>
    internal static bool TryDeposit<TReservations>(
        ContentSnapshot content,
        in InventoryState inventory,
        ContentId<ItemDefinition> item,
        int amount,
        TReservations reservations,
        EntityKey owner,
        out InventoryState updated)
        where TReservations : struct, IInventoryReservationQuery
    {
        updated = inventory;

        if (item.IsEmpty || amount <= 0 || !content.Definitions.Items.TryGet(item, out var definition))
        {
            return false;
        }

        var cap = InventoryOperations.MaxStack(definition);
        Span<ItemStack> slots = stackalloc ItemStack[InventoryState.Capacity];
        inventory.CopySlotsTo(slots);

        var remaining = amount;

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (reservations.IsSlotReserved(owner, index))
            {
                continue;
            }

            var stack = slots[index];
            if (stack.IsEmpty || !stack.Item.Equals(item) || stack.Amount >= cap)
            {
                continue;
            }

            var moved = Math.Min(cap - stack.Amount, remaining);
            slots[index] = new ItemStack(item, stack.Amount + moved);
            remaining -= moved;
        }

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (!slots[index].IsEmpty || reservations.IsSlotReserved(owner, index))
            {
                continue;
            }

            var moved = Math.Min(cap, remaining);
            slots[index] = new ItemStack(item, moved);
            remaining -= moved;
        }

        if (remaining > 0)
        {
            return false;
        }

        updated = Commit(inventory, slots);
        return true;
    }

    /// <summary>Copies the mutated working slots back into an inventory, touching only changed slots.</summary>
    private static InventoryState Commit(in InventoryState original, ReadOnlySpan<ItemStack> slots)
    {
        var next = original;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!next.GetSlot(index).Equals(slots[index]))
            {
                next = next.WithSlot(index, slots[index]);
            }
        }

        return next;
    }
}
