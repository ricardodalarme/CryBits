using System.Collections.Immutable;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>What one part of one bank holds for one owner.</summary>
/// <param name="Money">The money in it.</param>
/// <param name="Items">The occupied squares, counted across tabs.</param>
/// <param name="BoughtTabs">The tabs this owner paid for.</param>
public sealed record BankVault(int Money, ImmutableSortedDictionary<int, ItemStack> Items, int BoughtTabs = 0)
{
    /// <summary>A part nothing was ever put into.</summary>
    public static BankVault Empty { get; } = new(0, ImmutableSortedDictionary<int, ItemStack>.Empty);

    /// <summary>The stack in one square.</summary>
    public ItemStack Slot(int slot) => Items.GetValueOrDefault(slot);

    /// <summary>A copy with one square replaced.</summary>
    public BankVault With(int slot, ItemStack stack) =>
        this with
        {
            Items = stack.IsEmpty ? Items.Remove(slot) : Items.SetItem(slot, stack),
        };
}
