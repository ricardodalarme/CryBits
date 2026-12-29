using CryBits.Content.Definitions.Items;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Inventory;

/// <summary>
/// The one owner of a character's items and money: gives, takes and moves them, always respecting
/// trade reservations, writing the bag once and recording item history.
/// </summary>
/// <remarks>
/// <para>
/// Systems never write <see cref="InventoryState"/> themselves. They start a plan with
/// <see cref="Begin(ItemChangeContext, EntityHandle)"/>, chain every item and money change of
/// one action, and commit it once. A plan is all-or-nothing: the first step that does not fit leaves the
/// bag unchanged and makes every later step a no-op, so a shop purchase or a quest hand-in can never
/// deliver half of itself.
/// </para>
/// <para>
/// A slot reserved by a pending trade offer is never read or changed by a plan, and a precomputed bag
/// handed to <see cref="Apply(ItemChangeContext, EntityHandle, in InventoryState, string)"/> or
/// <see cref="Write(ItemChangeContext, EntityHandle, in InventoryState)"/> is refused with
/// <see cref="InventoryFailure.ReservationConflict"/> if it differs in any reserved slot.
/// </para>
/// <para>
/// Commits record history with the caller's reason through the optional <see cref="IItemHistoryJournal"/>.
/// The reason is free text, so a feature or game names its own without a database migration.
/// </para>
/// </remarks>
public sealed class ItemChanges
{
    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemHistoryJournal? _history;

    /// <summary>Initializes the owner.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when no trade domain reserves slots.
    /// </param>
    /// <param name="history">The item and money history port, or <see langword="null"/> when history is off.</param>
    public ItemChanges(IInventoryReservationQuery? reservations = null, IItemHistoryJournal? history = null)
    {
        _reservations = reservations;
        _history = history;
    }

    /// <summary>Starts an all-or-nothing change of one character's bag.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <returns>The plan to fill with <see cref="ItemChange"/> steps and commit once.</returns>
    public ItemChange Begin(ItemChangeContext context, EntityHandle target) => new(context, target, _reservations);

    /// <summary>Gives an amount of one item in one change and records the difference as history.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="item">The item definition to add.</param>
    /// <param name="amount">The number of items to add; must be positive.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure Give(
        ItemChangeContext context,
        EntityHandle target,
        ContentId<ItemDefinition> item,
        int amount,
        string reason
    )
    {
        var change = Begin(context, target);
        _ = change.Give(item, amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Takes an amount of one item in one change and records the difference as history.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="item">The item definition to remove.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure Take(
        ItemChangeContext context,
        EntityHandle target,
        ContentId<ItemDefinition> item,
        int amount,
        string reason
    )
    {
        var change = Begin(context, target);
        _ = change.Take(item, amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Takes an amount from one slot in one change and records the difference as history.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">The number of items to remove; must be positive.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure TakeAt(ItemChangeContext context, EntityHandle target, int slot, int amount, string reason)
    {
        var change = Begin(context, target);
        _ = change.TakeAt(slot, amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Moves stacks between two slots in one change.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="fromSlot">The zero-based slot to move from.</param>
    /// <param name="toSlot">The zero-based slot to move to.</param>
    /// <param name="amount">The number of items to move; clamped to the source stack.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure Move(
        ItemChangeContext context,
        EntityHandle target,
        int fromSlot,
        int toSlot,
        int amount,
        string reason
    )
    {
        var change = Begin(context, target);
        _ = change.Move(fromSlot, toSlot, amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Gives money, the catalog's currency item, in one change and records the difference.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="amount">The number of currency units to add; must be positive.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure GiveMoney(ItemChangeContext context, EntityHandle target, int amount, string reason)
    {
        var change = Begin(context, target);
        _ = change.GiveMoney(amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Takes money, the catalog's currency item, in one change and records the difference.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="amount">The number of currency units to remove; must be positive.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing changed.</returns>
    public InventoryFailure TakeMoney(ItemChangeContext context, EntityHandle target, int amount, string reason)
    {
        var change = Begin(context, target);
        _ = change.TakeMoney(amount);
        return Commit(context, in change, reason);
    }

    /// <summary>Commits a plan, writes the bag once and records every changed item as history.</summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="change">The plan built by <see cref="Begin"/>.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing was written.</returns>
    public InventoryFailure Commit(ItemChangeContext context, in ItemChange change, string reason)
    {
        var failure = WriteChange(context, in change);
        if (failure != InventoryFailure.None)
        {
            return failure;
        }

        var character = context.World.Entities.Key(change.Target);
        var before = change.Before;
        var after = change.After;
        ItemHistoryFacts.RecordInventoryDelta(
            context.Content,
            context.Tick.Tick,
            _history,
            character,
            before,
            after,
            reason
        );
        return InventoryFailure.None;
    }

    /// <summary>
    /// Commits a plan, writes the bag once and records one explicit history fact instead of the
    /// difference, such as a move to the ground or a pickup from it.
    /// </summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="change">The plan built by <see cref="Begin"/>.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <param name="kind">Whether the item was moved, created or destroyed.</param>
    /// <param name="item">The item definition the fact describes.</param>
    /// <param name="amount">How many units changed; must be positive.</param>
    /// <param name="other">The other character of the move, or <see cref="EntityKey.Empty"/>.</param>
    /// <param name="reference">The trade identity, or zero.</param>
    /// <param name="groundKey">The ground stack identity, or <see cref="EntityKey.Empty"/>.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing was written.</returns>
    public InventoryFailure Commit(
        ItemChangeContext context,
        in ItemChange change,
        string reason,
        ItemHistoryKind kind,
        ContentId<ItemDefinition> item,
        int amount,
        EntityKey other = default,
        ulong reference = 0,
        EntityKey groundKey = default
    )
    {
        var failure = WriteChange(context, in change);
        if (failure != InventoryFailure.None)
        {
            return failure;
        }

        var character = context.World.Entities.Key(change.Target);
        var before = ItemHistoryFacts.Total(change.Before, item);
        var after = ItemHistoryFacts.Total(change.After, item);
        ItemHistoryFacts.Record(
            context.Content,
            context.Tick.Tick,
            _history,
            character,
            kind,
            reason,
            item,
            amount,
            before,
            after,
            other,
            reference,
            groundKey
        );
        return InventoryFailure.None;
    }

    /// <summary>
    /// Writes a bag a feature computed itself, once, after checking that no reserved slot changed, and
    /// records the difference as history with the reason.
    /// </summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="after">The complete bag after the change.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing was written.</returns>
    public InventoryFailure Apply(
        ItemChangeContext context,
        EntityHandle target,
        in InventoryState after,
        string reason
    )
    {
        var change = Begin(context, target);
        if (change.Failure != InventoryFailure.None)
        {
            return change.Failure;
        }

        change.After = after;
        return Commit(context, in change, reason);
    }

    /// <summary>
    /// Writes a bag a feature computed itself, once, after checking that no reserved slot changed, without
    /// recording history. Use it when the feature stores its history atomically with its own change, such
    /// as a bank move or a trade.
    /// </summary>
    /// <param name="context">The tick the change belongs to.</param>
    /// <param name="target">The entity whose bag changes.</param>
    /// <param name="after">The complete bag after the change.</param>
    /// <returns><see cref="InventoryFailure.None"/> on success, otherwise why nothing was written.</returns>
    public InventoryFailure Write(ItemChangeContext context, EntityHandle target, in InventoryState after)
    {
        var change = Begin(context, target);
        if (change.Failure != InventoryFailure.None)
        {
            return change.Failure;
        }

        change.After = after;
        return WriteChange(context, in change);
    }

    private InventoryFailure WriteChange(ItemChangeContext context, in ItemChange change)
    {
        if (change.Failure != InventoryFailure.None)
        {
            return change.Failure;
        }

        var world = context.World;
        if (!world.Entities.IsAlive(change.Target) || !world.Has<InventoryState>(change.Target))
        {
            return InventoryFailure.MissingInventory;
        }

        var before = change.Before;
        var after = change.After;
        if (!ReservedUnchanged(context, change.Target, before, after))
        {
            return InventoryFailure.ReservationConflict;
        }

        if (!after.Equals(before))
        {
            using var write = world.Write<InventoryState>(change.Target);
            write.Value = after;
        }

        return InventoryFailure.None;
    }

    private bool ReservedUnchanged(
        ItemChangeContext context,
        EntityHandle target,
        in InventoryState before,
        in InventoryState after
    )
    {
        if (_reservations is null)
        {
            return true;
        }

        var world = context.World;
        if (!world.Entities.IsAlive(target))
        {
            return true;
        }

        var owner = world.Entities.Key(target);
        if (owner.IsEmpty)
        {
            return true;
        }

        for (var slot = 0; slot < InventoryState.Capacity; slot++)
        {
            if (_reservations.IsSlotReserved(owner, slot) && !before.GetSlot(slot).Equals(after.GetSlot(slot)))
            {
                return false;
            }
        }

        return true;
    }
}
