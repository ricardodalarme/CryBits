using System.Collections.Immutable;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Items;

/// <summary>
/// One drop of an NPC, rolled on its own chance. It gives one item, or picks from <see cref="OneOf"/>.
/// </summary>
/// <param name="Item">The item that is dropped, or <see langword="null"/> when the drop picks from a list.</param>
/// <param name="ChancePerMille">The drop chance in parts per thousand, from 0 to 1000.</param>
/// <param name="MinAmount">The inclusive minimum stack size of <paramref name="Item"/>.</param>
/// <param name="MaxAmount">The inclusive maximum stack size of <paramref name="Item"/>.</param>
public readonly record struct LootEntry(
    [property: Form("Item")] ContentId<ItemDefinition>? Item,
    [property: Form("Chance ‰", Min = 0, Max = 1000, Start = 1000)] int ChancePerMille,
    [property: Form("Min", Min = 1, Start = 1)] int MinAmount,
    [property: Form("Max", Min = 1, Start = 1)] int MaxAmount
)
{
    /// <summary>The most picks one drop can make.</summary>
    public const int MaxPicks = 20;

    /// <summary>The most choices one drop can hold.</summary>
    public const int MaxChoices = 100;

    /// <summary>What the killer has to meet for this drop to count.</summary>
    [Form("Only when")]
    public ImmutableArray<Condition> Conditions
    {
        get => ContentArrays.Normalize(field);
        init;
    }

    /// <summary>The weighted choices picked in place of <see cref="Item"/>.</summary>
    [Form("Or one of", "Leave the item empty to pick from this list by weight. A choice with no item gives nothing.")]
    public ImmutableArray<LootChoice> OneOf
    {
        get => ContentArrays.Normalize(field);
        init;
    }

    /// <summary>How many times <see cref="OneOf"/> is picked from.</summary>
    [Form("Picks", "How many times the list is picked from.", Min = 1, Max = MaxPicks, Start = 1)]
    public int Picks
    {
        get => Math.Max(field, 1);
        init;
    }

    /// <summary>Whether one defeat can pick the same choice only once.</summary>
    [Form("No repeats", "One defeat never picks the same choice twice.")]
    public bool NoRepeats { get; init; }
}

/// <summary>One choice of a drop that picks from a list.</summary>
/// <param name="Item">The item, or <see langword="null"/> for nothing.</param>
/// <param name="Weight">The share of the list; twice the weight is picked twice as often.</param>
/// <param name="MinAmount">The smallest stack.</param>
/// <param name="MaxAmount">The largest stack.</param>
public readonly record struct LootChoice(
    [property: Form("Item")] ContentId<ItemDefinition>? Item,
    [property: Form("Weight", Min = 1, Start = 1)] int Weight,
    [property: Form("Min", Min = 1, Start = 1)] int MinAmount,
    [property: Form("Max", Min = 1, Start = 1)] int MaxAmount
)
{
    /// <summary>What the killer has to meet for this choice to count.</summary>
    [Form("Only when")]
    public ImmutableArray<Condition> Conditions
    {
        get => ContentArrays.Normalize(field);
        init;
    }
}
