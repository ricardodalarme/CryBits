using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace CryBits.Content.Definitions;

/// <summary>
/// The catalogue of items offered by one merchant.
/// </summary>
[FormType(TextKey = "shop",
    NameHelp = "The shop name players read when they open it.",
    DescriptionHelp = "A short sentence about what the shop sells.",
    Groups = ["General", "Stock", "Access"])]
[Definition("shop", List = "shops", Title = "Shops")]
public sealed record ShopDefinition : Definition<ShopDefinition>
{
    private readonly ImmutableArray<ShopItem> _items = [];
    private readonly ImmutableArray<Condition> _entryConditions = [];
    private readonly ImmutableArray<Condition> _buyConditions = [];

    /// <summary>The items the shop offers. An empty array means the shop trades nothing.</summary>
    [Form("Stock", "The items the shop trades.", Group = "Stock")]
    public ImmutableArray<ShopItem> Items
    {
        get => _items;
        init => _items = ContentArrays.Normalize(value);
    }

    /// <summary>The hour the shop opens. Equal to <see cref="CloseHour"/> means it never closes.</summary>
    [DisplayName("Opens at")]
    [Description("The hour the shop opens, from 0 to 23. The same hour twice means it never closes.")]
    [Range(0, 23)]
    [Form(Hidden = true)]
    public int OpenHour { get; init; }

    /// <summary>The hour the shop closes.</summary>
    [DisplayName("Closes at")]
    [Description("The hour the shop closes, from 0 to 23.")]
    [Range(0, 23)]
    [Form(Hidden = true)]
    public int CloseHour { get; init; }

    /// <summary>Whether the shop serves at an hour of the day.</summary>
    public bool IsOpenAt(int hour) =>
        OpenHour == CloseHour ||
        (OpenHour < CloseHour ? hour >= OpenHour && hour < CloseHour : hour >= OpenHour || hour < CloseHour);

    /// <summary>Shared conditions that must hold for a character to open this shop.</summary>
    [Form("Can be opened only when", "Every condition must hold to open this shop.", Group = "Access")]
    public ImmutableArray<Condition> EntryConditions
    {
        get => _entryConditions;
        init => _entryConditions = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to buy from this shop.</summary>
    [Form("Can buy only when", "Every condition must hold to buy an item from this shop.", Group = "Access")]
    public ImmutableArray<Condition> BuyConditions
    {
        get => _buyConditions;
        init => _buyConditions = ContentArrays.Normalize(value);
    }
}
