using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// One bank: how much it holds. Every place that names the same definition shows the same contents; places
/// that should not share name different definitions.
/// </summary>
[FormType(
    TextKey = "bank",
    NameHelp = "The bank name players read when they open it.",
    DescriptionHelp = "A short note about who keeps this bank.",
    Groups = ["General", "Space", "Rules", "Tabs"]
)]
[Definition("bank", List = "banks", Title = "Banks")]
public sealed record BankDefinition : Definition<BankDefinition>
{
    /// <summary>The most squares one tab can have.</summary>
    public const int MaxTabSlots = 40;

    /// <summary>The most tabs one part of a bank can have.</summary>
    public const int MaxTabs = 8;

    /// <summary>The squares of one tab.</summary>
    [DisplayName("Squares per tab")]
    [Description("How many items one tab holds.")]
    [Range(1, MaxTabSlots)]
    [Form(Group = "Space")]
    public int TabSlots { get; init; } = 30;

    /// <summary>The tabs every character has from the start.</summary>
    [DisplayName("Tabs")]
    [Description("How many tabs each character has for free.")]
    [Range(1, MaxTabs)]
    [Form(Group = "Space")]
    public int Tabs { get; init; } = 1;

    /// <summary>Tabs of the part that all characters of an account see; zero for none.</summary>
    [DisplayName("Account tabs")]
    [Description("Tabs every character of an account sees. 0 means the bank has no shared part.")]
    [Range(0, MaxTabs)]
    [Form(Group = "Space")]
    public int SharedTabs { get; init; }

    /// <summary>How many more tabs each part can be given for money.</summary>
    [DisplayName("Tabs for sale")]
    [Description("How many more tabs can be bought, in the character's part and in the account's part.")]
    [Range(0, MaxTabs)]
    [Form(Group = "Space")]
    public int BuyableTabs { get; init; }

    /// <summary>The price of the first bought tab; each next one costs this much more.</summary>
    [DisplayName("Tab price")]
    [Description("What the first bought tab costs. Each next one costs this much more.")]
    [Range(0, 1_000_000)]
    [Form(Group = "Space")]
    public int TabPrice { get; init; } = 100;

    /// <summary>How many of one stackable item a square of the bank holds; zero for the item's own.</summary>
    [DisplayName("Stack size")]
    [Description("How many of one stackable item a square of this bank holds. 0 uses the item's own number.")]
    [Range(0, 1_000_000)]
    [Form(Group = "Rules")]
    public int StackSize { get; init; }

    /// <summary>What putting an item in costs; zero for free.</summary>
    [DisplayName("Fee")]
    [Description("What each deposit of an item costs, taken from the bag. 0 means free.")]
    [Range(0, 1_000_000)]
    [Form(Group = "Rules")]
    public int Fee { get; init; }

    /// <summary>Items this bank never takes.</summary>
    [Form("Never takes", "Items this bank refuses.", Group = "Rules", Each = "Item")]
    public ImmutableArray<ContentId<ItemDefinition>> Forbidden
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The names and pictures of the tabs, in order; tabs beyond the list are numbered.</summary>
    [Form(
        "Tab names and pictures",
        "The name and picture of each tab, in order. Tabs without one are numbered.",
        Group = "Tabs"
    )]
    public ImmutableArray<BankTabLook> TabLooks
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];
}
