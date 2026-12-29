using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.History;

/// <summary>Allocation-free helpers the systems use to report item and money history facts.</summary>
public static class ItemHistoryFacts
{
    /// <summary>The largest number of distinct items one inventory delta can name.</summary>
    private const int MaxDistinct = InventoryState.Capacity * 2;

    /// <summary>Whether an item definition is the game's currency.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="item">The item definition.</param>
    /// <returns><see langword="true"/> when the item is of kind <see cref="ItemKind.Currency"/>.</returns>
    public static bool IsCurrency(in ContentSnapshot content, ContentId<ItemDefinition> item) =>
        content.Definitions.Items.TryGet(item, out var definition) && definition.Kind == ItemKind.Currency;

    /// <summary>Counts one item across an inventory's slots.</summary>
    /// <param name="inventory">The inventory to count.</param>
    /// <param name="item">The item definition.</param>
    /// <returns>The total amount of that item held.</returns>
    public static int Total(in InventoryState inventory, ContentId<ItemDefinition> item)
    {
        var total = 0;
        var slots = inventory.Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    /// <summary>Reports one explicit fact when a journal is composed.</summary>
    /// <param name="context">The tick context, for the content, tick and world.</param>
    /// <param name="journal">The history port, or <see langword="null"/> when history is off.</param>
    /// <param name="character">The durable character whose holding changed.</param>
    /// <param name="kind">Whether the item or money was created, moved or destroyed.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <param name="item">The item definition of the stack.</param>
    /// <param name="amount">How many units changed.</param>
    /// <param name="before">The character's count before.</param>
    /// <param name="after">The character's count after.</param>
    /// <param name="other">The other character, or <see cref="EntityKey.Empty"/>.</param>
    /// <param name="reference">The trade identity, or zero.</param>
    /// <param name="groundKey">The ground stack identity, or <see cref="EntityKey.Empty"/>.</param>
    public static void Record(
        in SystemContext context,
        IItemHistoryJournal? journal,
        EntityKey character,
        ItemHistoryKind kind,
        string reason,
        ContentId<ItemDefinition> item,
        int amount,
        int before,
        int after,
        EntityKey other = default,
        ulong reference = 0,
        EntityKey groundKey = default
    ) =>
        Record(
            context.Content,
            context.Tick.Tick,
            journal,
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

    /// <summary>Reports one explicit fact for a system that carries the tick's values, not its context.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="journal">The history port, or <see langword="null"/> when history is off.</param>
    /// <param name="character">The durable character whose holding changed.</param>
    /// <param name="kind">Whether the item or money was created, moved or destroyed.</param>
    /// <param name="reason">Why the change happened.</param>
    /// <param name="item">The item definition of the stack.</param>
    /// <param name="amount">How many units changed.</param>
    /// <param name="before">The character's count before.</param>
    /// <param name="after">The character's count after.</param>
    /// <param name="other">The other character, or <see cref="EntityKey.Empty"/>.</param>
    /// <param name="reference">The trade identity, or zero.</param>
    /// <param name="groundKey">The ground stack identity, or <see cref="EntityKey.Empty"/>.</param>
    internal static void Record(
        ContentSnapshot content,
        Tick tick,
        IItemHistoryJournal? journal,
        EntityKey character,
        ItemHistoryKind kind,
        string reason,
        ContentId<ItemDefinition> item,
        int amount,
        int before,
        int after,
        EntityKey other = default,
        ulong reference = 0,
        EntityKey groundKey = default
    )
    {
        if (journal is null || character.IsEmpty || item.IsEmpty || amount <= 0)
        {
            return;
        }

        var fact = new ItemHistoryFact(
            kind,
            reason,
            character,
            other,
            item,
            amount,
            before,
            after,
            IsCurrency(content, item),
            tick,
            reference,
            groundKey
        );
        _ = journal.TryRecord(in fact);
    }

    /// <summary>
    /// Reports every item whose count changed between two inventories as created (increase) or destroyed
    /// (decrease). Use this for shop purchases and sales, consumption and quest hand-ins.
    /// </summary>
    /// <param name="context">The tick context.</param>
    /// <param name="journal">The history port, or <see langword="null"/> when history is off.</param>
    /// <param name="actor">The character handle whose inventory changed.</param>
    /// <param name="before">The inventory before the change.</param>
    /// <param name="after">The inventory after the change.</param>
    /// <param name="reason">Why the change happened.</param>
    public static void RecordInventoryDelta(
        in SystemContext context,
        IItemHistoryJournal? journal,
        EntityHandle actor,
        in InventoryState before,
        in InventoryState after,
        string reason
    )
    {
        if (journal is null || !context.World.Entities.IsAlive(actor))
        {
            return;
        }

        RecordInventoryDelta(
            context.Content,
            context.Tick.Tick,
            journal,
            context.World.Entities.Key(actor),
            before,
            after,
            reason
        );
    }

    /// <summary>Reports every item whose count changed between two inventories as created or destroyed.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="journal">The history port, or <see langword="null"/> when history is off.</param>
    /// <param name="character">The durable identity of the character whose bag changed.</param>
    /// <param name="before">The inventory before the change.</param>
    /// <param name="after">The inventory after the change.</param>
    /// <param name="reason">Why the change happened.</param>
    internal static void RecordInventoryDelta(
        ContentSnapshot content,
        Tick tick,
        IItemHistoryJournal? journal,
        EntityKey character,
        in InventoryState before,
        in InventoryState after,
        string reason
    )
    {
        if (journal is null || character.IsEmpty)
        {
            return;
        }

        Span<ContentId<ItemDefinition>> items = stackalloc ContentId<ItemDefinition>[MaxDistinct];
        Span<int> beforeTotals = stackalloc int[MaxDistinct];
        Span<int> afterTotals = stackalloc int[MaxDistinct];
        var count = 0;

        Accumulate(before, items, beforeTotals, ref count, after: false);
        Accumulate(after, items, afterTotals, ref count, after: true);

        for (var index = 0; index < count; index++)
        {
            var difference = afterTotals[index] - beforeTotals[index];
            if (difference == 0)
            {
                continue;
            }

            var kind = difference > 0 ? ItemHistoryKind.Created : ItemHistoryKind.Destroyed;
            var amount = Math.Abs(difference);
            Record(
                content,
                tick,
                journal,
                character,
                kind,
                reason,
                items[index],
                amount,
                beforeTotals[index],
                afterTotals[index]
            );
        }
    }

    private static void Accumulate(
        in InventoryState inventory,
        Span<ContentId<ItemDefinition>> items,
        Span<int> totals,
        ref int count,
        bool after
    )
    {
        var slots = inventory.Slots;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty)
            {
                continue;
            }

            var index = IndexOf(items, count, stack.Item);
            if (index < 0)
            {
                index = count;
                items[index] = stack.Item;
                count++;
            }

            if (after)
            {
                totals[index] += stack.Amount;
            }
            else
            {
                totals[index] += stack.Amount;
            }
        }
    }

    private static int IndexOf(ReadOnlySpan<ContentId<ItemDefinition>> items, int count, ContentId<ItemDefinition> item)
    {
        for (var index = 0; index < count; index++)
        {
            if (items[index].Equals(item))
            {
                return index;
            }
        }

        return -1;
    }
}
