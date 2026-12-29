using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Inventory;

/// <summary>The tick facts an item change reads: the world, its content snapshot and the tick.</summary>
/// <remarks>
/// The context is separate from <see cref="SystemContext"/> because effect handlers receive an
/// <see cref="Effects.EffectContext"/> instead. Both can make one, and <see cref="ItemChanges"/> takes it
/// by value, so a change carries no reference to either context past the call.
/// </remarks>
public readonly struct ItemChangeContext
{
    /// <summary>Creates the context of one tick from the scheduler context.</summary>
    /// <param name="context">The tick context of the running system.</param>
    public ItemChangeContext(in SystemContext context)
        : this(context.World, context.Content, context.Tick) { }

    /// <summary>Creates the context of one tick from the values a handler already holds.</summary>
    /// <param name="world">The world the tick mutates.</param>
    /// <param name="content">The content snapshot pinned for the tick.</param>
    /// <param name="tick">The timing context of the tick.</param>
    public ItemChangeContext(World world, ContentSnapshot content, TickContext tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        World = world;
        Content = content;
        Tick = tick;
    }

    /// <summary>The world the tick mutates.</summary>
    public World World { get; }

    /// <summary>The content snapshot pinned for the tick.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The timing context of the tick.</summary>
    public TickContext Tick { get; }
}

/// <summary>One all-or-nothing change to a character's bag, built by <see cref="ItemChanges.Begin"/>.</summary>
/// <remarks>
/// Every step computes the next bag without touching the world. The first failure is kept in
/// <see cref="Failure"/> and later steps do nothing, so either every change applies or none does.
/// <see cref="ItemChanges.Commit(ItemChangeContext, in ItemChange, string)"/> writes the result once and
/// records the history.
/// </remarks>
public struct ItemChange
{
    private readonly ContentSnapshot? _content;
    private readonly IInventoryReservationQuery? _reservations;
    private readonly EntityKey _owner;

    internal ItemChange(ItemChangeContext context, EntityHandle target, IInventoryReservationQuery? reservations)
    {
        _content = context.Content;
        _reservations = reservations;
        Target = target;

        var world = context.World;
        var present = world.Entities.IsAlive(target) && world.Has<InventoryState>(target);
        _owner = present ? world.Entities.Key(target) : default;
        Before = present ? world.Read<InventoryState>(target) : InventoryState.Empty;
        After = Before;
        Failure = present ? InventoryFailure.None : InventoryFailure.MissingInventory;
    }

    /// <summary>The entity whose bag changes.</summary>
    public EntityHandle Target { get; }

    /// <summary>The bag before the first change.</summary>
    public InventoryState Before { get; }

    /// <summary>The bag after every change accepted so far.</summary>
    public InventoryState After { get; internal set; }

    /// <summary>The reason the plan failed, or <see cref="InventoryFailure.None"/> when it can commit.</summary>
    public InventoryFailure Failure { get; private set; }

    /// <summary>Adds an amount of one item, stacking into existing unreserved stacks and then empty slots.</summary>
    /// <param name="item">The item definition to add.</param>
    /// <param name="amount">The number of items to add; must be positive.</param>
    /// <returns><see langword="true"/> when the whole amount fits into unreserved slots.</returns>
    public bool Give(ContentId<ItemDefinition> item, int amount)
    {
        if (!Ready())
        {
            return false;
        }

        var failure = InventoryOperations.TryAdd(
            _content!,
            After,
            item,
            amount,
            _reservations,
            _owner,
            out var updated
        );
        if (failure != InventoryFailure.None)
        {
            Failure = failure;
            return false;
        }

        After = updated;
        return true;
    }

    /// <summary>Removes an amount of one item from the unreserved slots, in ascending slot order.</summary>
    /// <param name="item">The item definition to remove.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <returns><see langword="true"/> when the whole amount was available.</returns>
    public bool Take(ContentId<ItemDefinition> item, int amount)
    {
        if (!Ready())
        {
            return false;
        }

        var failure = InventoryOperations.TryRemove(
            _content!,
            After,
            item,
            amount,
            _reservations,
            _owner,
            out var updated
        );
        if (failure != InventoryFailure.None)
        {
            Failure = failure;
            return false;
        }

        After = updated;
        return true;
    }

    /// <summary>Removes an amount from one specific slot.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <returns><see langword="true"/> when the slot held at least the amount and was not reserved.</returns>
    public bool TakeAt(int slot, int amount)
    {
        if (!Ready())
        {
            return false;
        }

        var reserved = InventoryOperations.IsReserved(_reservations, _owner, slot);
        var failure = InventoryOperations.TryRemoveAt(After, slot, amount, reserved, out var updated);
        if (failure != InventoryFailure.None)
        {
            Failure = failure;
            return false;
        }

        After = updated;
        return true;
    }

    /// <summary>Moves, merges, swaps or splits stacks between two slots.</summary>
    /// <param name="fromSlot">The zero-based slot to move from.</param>
    /// <param name="toSlot">The zero-based slot to move to.</param>
    /// <param name="amount">The number of items to move; clamped to the source stack.</param>
    /// <returns><see langword="true"/> when the move could be made in unreserved slots.</returns>
    public bool Move(int fromSlot, int toSlot, int amount)
    {
        if (!Ready())
        {
            return false;
        }

        if (amount <= 0)
        {
            Failure = InventoryFailure.InvalidAmount;
            return false;
        }

        if ((uint)fromSlot >= InventoryState.Capacity || (uint)toSlot >= InventoryState.Capacity)
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        if (
            InventoryOperations.IsReserved(_reservations, _owner, fromSlot)
            || InventoryOperations.IsReserved(_reservations, _owner, toSlot)
        )
        {
            Failure = InventoryFailure.ReservationConflict;
            return false;
        }

        var source = After.GetSlot(fromSlot);
        if (source.IsEmpty || fromSlot == toSlot)
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        if (toSlot >= _content!.Rules.Sizes.BagSlots)
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        var target = After.GetSlot(toSlot);
        var moved = Math.Min(amount, source.Amount);
        var room = 0;
        if (
            !target.IsEmpty
            && target.Item == source.Item
            && _content.Definitions.Items.TryGet(source.Item, out var definition)
            && definition.Stackable
        )
        {
            room = Math.Max(0, definition.MaxStack - target.Amount);
        }

        InventoryState next;
        if (target.IsEmpty || room > 0)
        {
            var count = target.IsEmpty ? moved : Math.Min(moved, room);
            next = After.WithSlot(toSlot, new ItemStack(source.Item, target.IsEmpty ? count : target.Amount + count));
            next = count == source.Amount ? next.ClearSlot(fromSlot) : next.WithAmount(fromSlot, source.Amount - count);
        }
        else if (moved == source.Amount)
        {
            next = After.WithSlot(toSlot, source).WithSlot(fromSlot, target);
        }
        else
        {
            Failure = InventoryFailure.InventoryFull;
            return false;
        }

        After = next;
        return true;
    }

    /// <summary>Adds money, the catalog's currency item, into the unreserved slots.</summary>
    /// <param name="amount">The number of currency units to add; must be positive.</param>
    /// <returns><see langword="true"/> when the whole amount fits.</returns>
    public bool GiveMoney(int amount)
    {
        if (!Ready())
        {
            return false;
        }

        if (!InventoryOperations.TryResolveCurrency(_content!, out var currency))
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        return Give(currency, amount);
    }

    /// <summary>Removes money, the catalog's currency item, from the unreserved slots.</summary>
    /// <param name="amount">The number of currency units to remove; must be positive.</param>
    /// <returns><see langword="true"/> when the whole amount was available.</returns>
    public bool TakeMoney(int amount)
    {
        if (!Ready())
        {
            return false;
        }

        if (!InventoryOperations.TryResolveCurrency(_content!, out var currency))
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        return Take(currency, amount);
    }

    /// <summary>Finds the first empty unreserved slot, in ascending slot order.</summary>
    /// <returns>The slot index, or <c>-1</c> when no slot is free.</returns>
    public int FindFreeSlot() =>
        Ready() ? InventoryOperations.FindFreeSlot(_content!, After, _reservations, _owner) : -1;

    /// <summary>Replaces one unreserved slot with a stack, or clears it with <see cref="ItemStack.Empty"/>.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="stack">The stack to store.</param>
    /// <returns><see langword="true"/> when the slot was in range and not reserved.</returns>
    public bool SetSlot(int slot, ItemStack stack)
    {
        if (!Ready())
        {
            return false;
        }

        if ((uint)slot >= InventoryState.Capacity)
        {
            Failure = InventoryFailure.UnknownItem;
            return false;
        }

        if (InventoryOperations.IsReserved(_reservations, _owner, slot))
        {
            Failure = InventoryFailure.ReservationConflict;
            return false;
        }

        After = After.WithSlot(slot, stack);
        return true;
    }

    private bool Ready()
    {
        if (Failure != InventoryFailure.None)
        {
            return false;
        }

        if (_content is null)
        {
            Failure = InventoryFailure.MissingInventory;
            return false;
        }

        return true;
    }
}
