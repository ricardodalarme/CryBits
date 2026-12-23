using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace CryBits.Content.Definitions;

/// <summary>
/// The catalogue of items offered by one merchant.
/// </summary>
public sealed record ShopDefinition : Definition<ShopDefinition>
{
    private readonly ImmutableArray<ShopItem> _items = [];

    /// <summary>The items the shop offers. An empty array means the shop trades nothing.</summary>
    public ImmutableArray<ShopItem> Items
    {
        get => _items;
        init => _items = ContentArrays.Normalize(value);
    }

    /// <summary>The hour the shop opens. Equal to <see cref="CloseHour"/> means it never closes.</summary>
    [DisplayName("Opens at")]
    [Description("The hour the shop opens, from 0 to 23. The same hour twice means it never closes.")]
    [Range(0, 23)]
    public int OpenHour { get; init; }

    /// <summary>The hour the shop closes.</summary>
    [DisplayName("Closes at")]
    [Description("The hour the shop closes, from 0 to 23.")]
    [Range(0, 23)]
    public int CloseHour { get; init; }

    /// <summary>Whether the shop serves at an hour of the day.</summary>
    public bool IsOpenAt(int hour) =>
        OpenHour == CloseHour ||
        (OpenHour < CloseHour ? hour >= OpenHour && hour < CloseHour : hour >= OpenHour || hour < CloseHour);
}
