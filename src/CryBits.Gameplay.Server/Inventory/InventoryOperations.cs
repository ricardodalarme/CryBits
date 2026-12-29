using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Inventory;

/// <summary>
/// The structured failure of one atomic inventory operation.
/// </summary>
/// <remarks>
/// The value is internal scheduling data, not wire data. Callers map it to a stable
/// <see cref="Contracts.Commands.CommandRejectionReason"/> before emitting a
/// rejection, so the reason a client sees never depends on an internal enum numbering.
/// </remarks>
public enum InventoryFailure
{
    /// <summary>The operation succeeded.</summary>
    None = 0,

    /// <summary>The item identity does not resolve in the pinned content snapshot.</summary>
    UnknownItem,

    /// <summary>The amount is zero or negative.</summary>
    InvalidAmount,

    /// <summary>The inventory does not hold enough of the item in unreserved slots.</summary>
    NotEnoughItems,

    /// <summary>The inventory has no unreserved slot or stack room for the result.</summary>
    InventoryFull,

    /// <summary>The addressed slot is reserved by a pending trade offer.</summary>
    ReservationConflict,

    /// <summary>The target entity is not alive or does not own an inventory.</summary>
    MissingInventory,
}

/// <summary>
/// The allocation-free inventory primitives shared by the inventory, equipment, hotbar, and shop systems.
/// </summary>
/// <remarks>
/// <para>
/// Every helper computes a complete next <see cref="InventoryState"/> without touching the world, so a
/// caller can validate a multi-part transfer (currency plus item, or item plus swap) completely before it
/// opens the single write scope that commits it. A failure returns the original inventory, which is what
/// keeps items and currency conserved on every rejected operation.
/// </para>
/// <para>
/// The helpers never allocate: the working buffer is a <c>stackalloc</c> of
/// <see cref="InventoryState.Capacity"/> slots, the item catalog is a span, and slot order is fixed
/// ascending, so the outcome is deterministic. They use no LINQ, no reflection, and no randomness.
/// </para>
/// <para>
/// A reserved slot is never read or written by a mutation. A stack operation skips it and uses the
/// remaining slots; an operation that addresses one specific slot, such as equipping or consuming,
/// rejects with <see cref="InventoryFailure.ReservationConflict"/> instead.
/// </para>
/// </remarks>
internal static class InventoryOperations
{
    /// <summary>Determines whether one slot is reserved by a trade offer.</summary>
    /// <param name="reservations">The reservation seam, or <see langword="null"/> when W4-J is absent.</param>
    /// <param name="owner">The stable identity of the inventory owner.</param>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <returns><see langword="true"/> when the slot must not be mutated.</returns>
    internal static bool IsReserved(IInventoryReservationQuery? reservations, EntityKey owner, int slot) =>
        reservations is not null && reservations.IsSlotReserved(owner, slot);

    /// <summary>Gets the number of items one slot may hold for a definition.</summary>
    /// <param name="item">The item definition.</param>
    /// <returns>The stack cap; one for a non-stackable item.</returns>
    /// <remarks>
    /// A stackable definition with a non-positive <see cref="ItemDefinition.MaxStack"/> is treated as a cap
    /// of one instead of producing an unusable slot. Content validation owns the authored limit.
    /// </remarks>
    internal static int MaxStack(in ItemDefinition item) => item.Stackable ? Math.Max(1, item.MaxStack) : 1;

    /// <summary>Finds the first unreserved empty slot, in ascending slot order.</summary>
    /// <param name="content">The pinned content, which says how big a bag is.</param>
    /// <param name="inventory">The inventory to search.</param>
    /// <param name="reservations">The reservation seam, or <see langword="null"/>.</param>
    /// <param name="owner">The stable identity of the inventory owner.</param>
    /// <returns>The slot index, or <c>-1</c> when every slot is filled or reserved.</returns>
    internal static int FindFreeSlot(
        ContentSnapshot content,
        in InventoryState inventory,
        IInventoryReservationQuery? reservations,
        EntityKey owner
    )
    {
        var slots = inventory.Slots[..content.Rules.Sizes.BagSlots];

        for (var index = 0; index < slots.Length; index++)
        {
            if (slots[index].IsEmpty && !IsReserved(reservations, owner, index))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Adds an amount of one item, stacking into existing stacks first and then filling empty slots.
    /// </summary>
    /// <param name="content">The pinned content snapshot that resolves the item.</param>
    /// <param name="inventory">The inventory to add to; it is never mutated.</param>
    /// <param name="item">The item definition to add.</param>
    /// <param name="amount">The number of items to add; must be positive.</param>
    /// <param name="reservations">The reservation seam, or <see langword="null"/>.</param>
    /// <param name="owner">The stable identity of the inventory owner.</param>
    /// <param name="updated">The new inventory on success, or the original inventory on failure.</param>
    /// <returns><see cref="InventoryFailure.None"/> when the whole amount fits.</returns>
    internal static InventoryFailure TryAdd(
        ContentSnapshot content,
        in InventoryState inventory,
        ContentId<ItemDefinition> item,
        int amount,
        IInventoryReservationQuery? reservations,
        EntityKey owner,
        out InventoryState updated
    )
    {
        updated = inventory;

        if (amount <= 0)
        {
            return InventoryFailure.InvalidAmount;
        }

        if (item.IsEmpty || !content.Definitions.Items.TryGet(item, out var definition))
        {
            return InventoryFailure.UnknownItem;
        }

        var cap = MaxStack(definition);
        Span<ItemStack> slots = stackalloc ItemStack[InventoryState.Capacity];
        inventory.CopySlotsTo(slots);

        var remaining = amount;

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (IsReserved(reservations, owner, index))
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

        for (var index = 0; index < content.Rules.Sizes.BagSlots && remaining > 0; index++)
        {
            if (!slots[index].IsEmpty || IsReserved(reservations, owner, index))
            {
                continue;
            }

            var moved = Math.Min(cap, remaining);
            slots[index] = new ItemStack(item, moved);
            remaining -= moved;
        }

        if (remaining > 0)
        {
            updated = inventory;
            return InventoryFailure.InventoryFull;
        }

        updated = Commit(inventory, slots);
        return InventoryFailure.None;
    }

    /// <summary>
    /// Removes an amount of one item from the unreserved slots, in ascending slot order.
    /// </summary>
    /// <param name="content">The pinned content snapshot that resolves the item.</param>
    /// <param name="inventory">The inventory to remove from; it is never mutated.</param>
    /// <param name="item">The item definition to remove.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <param name="reservations">The reservation seam, or <see langword="null"/>.</param>
    /// <param name="owner">The stable identity of the inventory owner.</param>
    /// <param name="updated">The new inventory on success, or the original inventory on failure.</param>
    /// <returns><see cref="InventoryFailure.None"/> when the whole amount was removed.</returns>
    /// <remarks>
    /// The check is all-or-nothing: the slot contents are counted before a single slot is changed, so a
    /// shortfall leaves every stack intact instead of partially draining one.
    /// </remarks>
    internal static InventoryFailure TryRemove(
        ContentSnapshot content,
        in InventoryState inventory,
        ContentId<ItemDefinition> item,
        int amount,
        IInventoryReservationQuery? reservations,
        EntityKey owner,
        out InventoryState updated
    )
    {
        updated = inventory;

        if (amount <= 0)
        {
            return InventoryFailure.InvalidAmount;
        }

        if (item.IsEmpty || !content.Definitions.Items.TryGet(item, out _))
        {
            return InventoryFailure.UnknownItem;
        }

        var available = 0L;
        var current = inventory.Slots;

        for (var index = 0; index < current.Length; index++)
        {
            if (IsReserved(reservations, owner, index))
            {
                continue;
            }

            if (!current[index].IsEmpty && current[index].Item.Equals(item))
            {
                available += current[index].Amount;
            }
        }

        if (available < amount)
        {
            return InventoryFailure.NotEnoughItems;
        }

        Span<ItemStack> slots = stackalloc ItemStack[InventoryState.Capacity];
        inventory.CopySlotsTo(slots);

        var remaining = amount;

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (IsReserved(reservations, owner, index))
            {
                continue;
            }

            var stack = slots[index];
            if (stack.IsEmpty || !stack.Item.Equals(item))
            {
                continue;
            }

            var taken = Math.Min(stack.Amount, remaining);
            remaining -= taken;
            slots[index] = taken == stack.Amount ? ItemStack.Empty : new ItemStack(item, stack.Amount - taken);
        }

        updated = Commit(inventory, slots);
        return InventoryFailure.None;
    }

    /// <summary>Removes an amount from one specific inventory slot.</summary>
    /// <param name="inventory">The inventory to remove from; it is never mutated.</param>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <param name="reserved">Whether the slot is reserved by a trade offer.</param>
    /// <param name="updated">The new inventory on success, or the original inventory on failure.</param>
    /// <returns><see cref="InventoryFailure.None"/> when the whole amount was removed.</returns>
    internal static InventoryFailure TryRemoveAt(
        in InventoryState inventory,
        int slot,
        int amount,
        bool reserved,
        out InventoryState updated
    )
    {
        updated = inventory;

        if (amount <= 0)
        {
            return InventoryFailure.InvalidAmount;
        }

        if ((uint)slot >= InventoryState.Capacity)
        {
            return InventoryFailure.UnknownItem;
        }

        if (reserved)
        {
            return InventoryFailure.ReservationConflict;
        }

        var stack = inventory.GetSlot(slot);
        if (stack.IsEmpty)
        {
            return InventoryFailure.NotEnoughItems;
        }

        if (stack.Amount < amount)
        {
            return InventoryFailure.NotEnoughItems;
        }

        updated =
            stack.Amount == amount ? inventory.ClearSlot(slot) : inventory.WithAmount(slot, stack.Amount - amount);
        return InventoryFailure.None;
    }

    /// <summary>Resolves the single item definition that acts as the shop currency.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="currency">The currency item identity, or <see cref="ContentId{T}.Empty"/> on failure.</param>
    /// <returns>
    /// <see langword="true"/> when exactly one <see cref="ItemKind.Currency"/> definition exists.
    /// </returns>
    /// <remarks>
    /// <see cref="Content.Definitions.Shops.ShopDefinition"/> has no currency field. Until content adds one, the documented rule is that the
    /// catalog holds exactly one <see cref="ItemKind.Currency"/> item and that item is the medium of
    /// exchange. Zero or several currency items is a content gap: a purchase or sale is rejected instead of
    /// guessing a currency, and no new content type is invented here.
    /// </remarks>
    internal static bool TryResolveCurrency(ContentSnapshot content, out ContentId<ItemDefinition> currency)
    {
        var items = content.Definitions.Items.All;
        var found = ContentId<ItemDefinition>.Empty;

        for (var index = 0; index < items.Length; index++)
        {
            if (items[index].Kind != ItemKind.Currency)
            {
                continue;
            }

            if (!found.IsEmpty)
            {
                currency = ContentId<ItemDefinition>.Empty;
                return false;
            }

            found = items[index].Id;
        }

        currency = found;
        return !found.IsEmpty;
    }

    /// <summary>Copies the mutated working slots back into an inventory, touching only changed slots.</summary>
    /// <param name="original">The inventory the working buffer was copied from.</param>
    /// <param name="slots">The mutated working buffer.</param>
    /// <returns>The new inventory.</returns>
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
