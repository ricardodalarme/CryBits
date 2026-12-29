using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Bank;

/// <summary>
/// The changes of a bank as values: a bag and a part of a bank go in, both come out changed, or a reason does.
/// Nothing is written here, so a refusal can never leave half a move.
/// </summary>
public static class BankOperations
{
    /// <summary>The tabs one part of a bank has, with what its owner bought.</summary>
    public static int Tabs(BankDefinition bank, BankPlace place, BankVault vault)
    {
        var free = place == BankPlace.Shared ? bank.SharedTabs : bank.Tabs;
        return free <= 0 ? 0 : Math.Min(free + vault.BoughtTabs, BankDefinition.MaxTabs);
    }

    /// <summary>The squares one part of a bank has.</summary>
    public static int Capacity(BankDefinition bank, BankPlace place, BankVault vault) =>
        bank.TabSlots * Tabs(bank, place, vault);

    /// <summary>What the next tab of a part costs, or <see langword="null"/> when none is for sale.</summary>
    public static long? NextTabPrice(BankDefinition bank, BankPlace place, BankVault vault) =>
        vault.BoughtTabs >= bank.BuyableTabs || Tabs(bank, place, vault) is 0 or >= BankDefinition.MaxTabs
            ? null
            : (long)bank.TabPrice * (vault.BoughtTabs + 1);

    /// <summary>Moves units from one square to another, or to wherever they fit.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="bank">The bank being used.</param>
    /// <param name="move">The move to make.</param>
    /// <param name="bag">The character's bag, changed on success.</param>
    /// <param name="vault">The bank's part, changed on success.</param>
    /// <param name="reservations">The trade reservation seam, or <see langword="null"/> when no trade reserves slots.</param>
    /// <param name="owner">The inventory owner whose reserved slots are left alone.</param>
    /// <returns><see langword="null"/> on success, otherwise why nothing changed.</returns>
    public static CommandRejectionReason? Move(
        ContentSnapshot content,
        BankDefinition bank,
        in MoveBankItem move,
        ref InventoryState bag,
        ref BankVault vault,
        IInventoryReservationQuery? reservations = null,
        EntityKey owner = default
    )
    {
        var (from, to, amount) = (move.From, move.To, move.Amount);
        var place = from == BankPlace.Bag ? to : from;
        if (
            place is not (BankPlace.Personal or BankPlace.Shared)
            || (from != BankPlace.Bag && to != BankPlace.Bag && from != to)
        )
        {
            return CommandRejectionReason.InvalidState;
        }

        var side = new Sides(bag, vault);
        var capacity = Capacity(bank, place, vault);
        var bagSize = content.Rules.Sizes.BagSlots;

        // A bank made smaller keeps what it held: it can be taken from beyond the end, never put there.
        var fromSize = from == BankPlace.Bag ? bagSize : MoveBankItem.MaxSlots;
        var toSize = to == BankPlace.Bag ? bagSize : capacity;
        if (move.FromSlot < 0 || move.FromSlot >= fromSize || move.ToSlot >= toSize)
        {
            return CommandRejectionReason.InvalidState;
        }

        var source = side.Get(from, move.FromSlot);
        if (
            source.IsEmpty
            || amount <= 0
            || amount > source.Amount
            || !content.Definitions.Items.TryGet(source.Item, out var item)
        )
        {
            return CommandRejectionReason.InvalidState;
        }

        if (
            (from == BankPlace.Bag && InventoryOperations.IsReserved(reservations, owner, move.FromSlot))
            || (
                to == BankPlace.Bag
                && move.ToSlot != MoveBankItem.AnySlot
                && InventoryOperations.IsReserved(reservations, owner, move.ToSlot)
            )
        )
        {
            return CommandRejectionReason.ReservationConflict;
        }

        if (
            to != BankPlace.Bag
            && Refusal(content, bank, to, source.Item) is { } refused
            && !IsMoney(content, source.Item)
        )
        {
            return refused;
        }

        // Money is a balance in a bank, not a stack in a square.
        if (IsMoney(content, source.Item) && from == BankPlace.Bag != (to == BankPlace.Bag))
        {
            if (from != BankPlace.Bag)
            {
                return CommandRejectionReason.InvalidState;
            }

            if ((long)vault.Money + amount > int.MaxValue)
            {
                return CommandRejectionReason.BankFull;
            }

            side.Set(from, move.FromSlot, new ItemStack(source.Item, source.Amount - amount));
            bag = side.Bag;
            vault = side.Vault with { Money = side.Vault.Money + amount };
            return null;
        }

        // A deposit is any bag stack ending up in the bank, a trade of places included.
        var deposits = from == BankPlace.Bag && to != BankPlace.Bag;

        // A bank may stack higher or lower than the bag does.
        var cap = StackCap(bank, to, item);
        var full = to == BankPlace.Bag ? CommandRejectionReason.InventoryFull : CommandRejectionReason.BankFull;
        if (move.ToSlot == MoveBankItem.AnySlot)
        {
            if (from == to || toSize == 0)
            {
                return CommandRejectionReason.InvalidState;
            }

            side.Set(from, move.FromSlot, new ItemStack(source.Item, source.Amount - amount));

            // The tab looked at is filled first, its stacks before its empty squares, and only then the others.
            var size = to == BankPlace.Bag ? toSize : bank.TabSlots;
            var tabs = toSize / size;
            var viewed = to == BankPlace.Bag ? 0 : Math.Clamp(move.Tab, 0, tabs - 1);
            var left = amount;
            for (var turn = 0; turn < tabs && left > 0; turn++)
            {
                var first = (viewed + turn) % tabs * size;
                for (var slot = first; slot < first + size && left > 0; slot++)
                {
                    if (to == BankPlace.Bag && InventoryOperations.IsReserved(reservations, owner, slot))
                    {
                        continue;
                    }

                    var there = side.Get(to, slot);
                    if (!there.IsEmpty && there.Item.Equals(source.Item) && there.Amount < cap)
                    {
                        var moved = Math.Min(cap - there.Amount, left);
                        side.Set(to, slot, new ItemStack(source.Item, there.Amount + moved));
                        left -= moved;
                    }
                }

                for (var slot = first; slot < first + size && left > 0; slot++)
                {
                    if (
                        (to == BankPlace.Bag && InventoryOperations.IsReserved(reservations, owner, slot))
                        || !side.Get(to, slot).IsEmpty
                    )
                    {
                        continue;
                    }

                    var moved = Math.Min(cap, left);
                    side.Set(to, slot, new ItemStack(source.Item, moved));
                    left -= moved;
                }
            }

            if (left > 0)
            {
                return full;
            }
        }
        else
        {
            if (from == to && move.FromSlot == move.ToSlot)
            {
                return CommandRejectionReason.InvalidState;
            }

            var there = side.Get(to, move.ToSlot);
            if (there.IsEmpty || there.Item.Equals(source.Item))
            {
                var moved = Math.Min(cap - there.Amount, amount);
                if (moved <= 0)
                {
                    return full;
                }

                side.Set(from, move.FromSlot, new ItemStack(source.Item, source.Amount - moved));
                side.Set(to, move.ToSlot, new ItemStack(source.Item, there.Amount + moved));
            }
            else
            {
                // Two different stacks trade places, which only a whole stack can do.
                if (
                    amount != source.Amount
                    || (from != BankPlace.Bag && move.FromSlot >= capacity)
                    || source.Amount > cap
                    || !Fits(content, bank, from, there)
                )
                {
                    return full;
                }

                // What was there goes back, so it must be allowed where the source was.
                if (from != BankPlace.Bag && Refusal(content, bank, from, there.Item) is { } back)
                {
                    return back;
                }

                side.Set(from, move.FromSlot, there);
                side.Set(to, move.ToSlot, source);
                deposits |= to == BankPlace.Bag && from != BankPlace.Bag;
            }
        }

        var next = side.Bag;
        if (
            deposits
            && bank.Fee > 0
            && InventoryOperations.TryResolveCurrency(content, out var coin)
            && InventoryOperations.TryRemove(content, next, coin, bank.Fee, reservations, owner, out next)
                != InventoryFailure.None
        )
        {
            return CommandRejectionReason.NotEnoughCurrency;
        }

        bag = next;
        vault = side.Vault;
        return null;
    }

    /// <summary>Puts money into a part of a bank, or takes it out.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="bank">The bank being used.</param>
    /// <param name="move">The money move to make.</param>
    /// <param name="owner">The inventory owner whose reserved slots are left alone.</param>
    /// <param name="bag">The character's bag, changed on success.</param>
    /// <param name="vault">The bank's part, changed on success.</param>
    /// <param name="reservations">The trade reservation seam, or <see langword="null"/> when no trade reserves slots.</param>
    /// <returns><see langword="null"/> on success, otherwise why nothing changed.</returns>
    public static CommandRejectionReason? MoveMoney(
        ContentSnapshot content,
        BankDefinition bank,
        in MoveBankMoney move,
        EntityKey owner,
        ref InventoryState bag,
        ref BankVault vault,
        IInventoryReservationQuery? reservations = null
    )
    {
        if (
            move.Amount <= 0
            || move.Place is not (BankPlace.Personal or BankPlace.Shared)
            || (!move.Withdraw && Tabs(bank, move.Place, vault) == 0)
            || !InventoryOperations.TryResolveCurrency(content, out var currency)
        )
        {
            return CommandRejectionReason.InvalidState;
        }

        InventoryState next;
        long money = vault.Money;
        if (move.Withdraw)
        {
            if (money < move.Amount)
            {
                return CommandRejectionReason.NotEnoughCurrency;
            }

            if (
                InventoryOperations.TryAdd(content, bag, currency, move.Amount, reservations, owner, out next)
                != InventoryFailure.None
            )
            {
                return CommandRejectionReason.InventoryFull;
            }

            money -= move.Amount;
        }
        else
        {
            if (money + move.Amount > int.MaxValue)
            {
                return CommandRejectionReason.BankFull;
            }

            if (
                InventoryOperations.TryRemove(content, bag, currency, move.Amount, reservations, owner, out next)
                != InventoryFailure.None
            )
            {
                return CommandRejectionReason.NotEnoughCurrency;
            }

            money += move.Amount;
        }

        bag = next;
        vault = vault with { Money = (int)money };
        return null;
    }

    /// <summary>Stacks what is alike in one tab and orders it by kind and name.</summary>
    /// <returns><see langword="null"/> on success, otherwise why nothing changed.</returns>
    public static CommandRejectionReason? Sort(
        ContentSnapshot content,
        BankDefinition bank,
        BankPlace place,
        int tab,
        ref BankVault vault
    )
    {
        if (tab < 0 || tab >= Tabs(bank, place, vault))
        {
            return CommandRejectionReason.InvalidState;
        }

        var (start, size) = (tab * bank.TabSlots, bank.TabSlots);
        var totals = new Dictionary<ContentId<ItemDefinition>, long>();
        for (var slot = start; slot < start + size; slot++)
        {
            var stack = vault.Slot(slot);
            if (!stack.IsEmpty)
            {
                totals[stack.Item] = totals.GetValueOrDefault(stack.Item) + stack.Amount;
            }
        }

        var ordered = totals
            .Select(pair =>
                (pair.Key, pair.Value, Known: content.Definitions.Items.TryGet(pair.Key, out var item) ? item : null)
            )
            .OrderBy(static entry => entry.Known?.Kind)
            .ThenBy(static entry => entry.Known?.Name.Value, StringComparer.Ordinal)
            .ThenBy(static entry => entry.Key.Value);

        var next = vault;
        for (var slot = start; slot < start + size; slot++)
        {
            next = next.With(slot, default);
        }

        var at = start;
        foreach (var (id, total, known) in ordered)
        {
            long cap = known is null ? int.MaxValue : StackCap(bank, place, known);
            for (var left = total; left > 0; left -= Math.Min(cap, left))
            {
                // Stacks larger than the item now allows would not fit back into the tab.
                if (at >= start + size)
                {
                    return CommandRejectionReason.BankFull;
                }

                next = next.With(at++, new ItemStack(id, (int)Math.Min(cap, left)));
            }
        }

        vault = next;
        return null;
    }

    /// <summary>Buys one more tab of a part with the money in the bag.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="bank">The bank being used.</param>
    /// <param name="place">The part whose next tab is bought.</param>
    /// <param name="owner">The inventory owner whose reserved slots are left alone.</param>
    /// <param name="bag">The character's bag, changed on success.</param>
    /// <param name="vault">The bank's part, changed on success.</param>
    /// <param name="reservations">The trade reservation seam, or <see langword="null"/> when no trade reserves slots.</param>
    /// <returns><see langword="null"/> on success, otherwise why nothing changed.</returns>
    public static CommandRejectionReason? BuyTab(
        ContentSnapshot content,
        BankDefinition bank,
        BankPlace place,
        EntityKey owner,
        ref InventoryState bag,
        ref BankVault vault,
        IInventoryReservationQuery? reservations = null
    )
    {
        if (NextTabPrice(bank, place, vault) is not { } price)
        {
            return CommandRejectionReason.InvalidState;
        }

        if (price > 0)
        {
            if (
                !InventoryOperations.TryResolveCurrency(content, out var currency)
                || price > int.MaxValue
                || InventoryOperations.TryRemove(content, bag, currency, (int)price, reservations, owner, out var next)
                    != InventoryFailure.None
            )
            {
                return CommandRejectionReason.NotEnoughCurrency;
            }

            bag = next;
        }

        vault = vault with { BoughtTabs = vault.BoughtTabs + 1 };
        return null;
    }

    /// <summary>How many of an item one square of a place holds.</summary>
    public static int StackCap(BankDefinition bank, BankPlace place, ItemDefinition item)
    {
        var own = InventoryOperations.MaxStack(item);
        return place != BankPlace.Bag && bank.StackSize > 0 && item.Stackable ? bank.StackSize : own;
    }

    // Whether a stack that trades places is small enough for where it goes.
    private static bool Fits(ContentSnapshot content, BankDefinition bank, BankPlace place, ItemStack stack) =>
        content.Definitions.Items.TryGet(stack.Item, out var item) && stack.Amount <= StackCap(bank, place, item);

    private static bool IsMoney(ContentSnapshot content, ContentId<ItemDefinition> item) =>
        InventoryOperations.TryResolveCurrency(content, out var currency) && item.Equals(currency);

    // Why a stack may not lie in a part of a bank.
    private static CommandRejectionReason? Refusal(
        ContentSnapshot content,
        BankDefinition bank,
        BankPlace place,
        ContentId<ItemDefinition> id
    )
    {
        if (
            !content.Definitions.Items.TryGet(id, out var item)
            || item.Kind == ItemKind.Quest
            || IsMoney(content, id)
            || bank.Forbidden.Contains(id)
        )
        {
            return CommandRejectionReason.BankRefused;
        }

        return place == BankPlace.Shared && item.Bound ? CommandRejectionReason.BankBound : null;
    }

    // The two containers of one move, read and written by place.
    private struct Sides(InventoryState bag, BankVault vault)
    {
        public InventoryState Bag { get; private set; } = bag;

        public BankVault Vault { get; private set; } = vault;

        public readonly ItemStack Get(BankPlace place, int slot) =>
            place == BankPlace.Bag ? Bag.GetSlot(slot) : Vault.Slot(slot);

        public void Set(BankPlace place, int slot, ItemStack stack)
        {
            if (place == BankPlace.Bag)
            {
                Bag = Bag.WithSlot(slot, stack);
            }
            else
            {
                Vault = Vault.With(slot, stack);
            }
        }
    }
}
