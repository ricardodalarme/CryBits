using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Shops;

/// <summary>
/// One item offered by a shop.
/// </summary>
/// <param name="Item">The item definition that is traded.</param>
/// <param name="BuyPrice">The price a character pays to buy one unit.</param>
/// <param name="SellPrice">The price a character receives when selling one unit.</param>
public readonly record struct ShopItem(
    [property: Form("Item")] ContentId<ItemDefinition> Item,
    [property: Form("Buy price", Min = 0, Start = 10)] int BuyPrice,
    [property: Form("Sell price", Min = 0, Start = 5)] int SellPrice
);
