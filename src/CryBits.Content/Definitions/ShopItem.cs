using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// One item offered by a shop.
/// </summary>
/// <param name="Item">The item definition that is traded.</param>
/// <param name="BuyPrice">The price a character pays to buy one unit.</param>
/// <param name="SellPrice">The price a character receives when selling one unit.</param>
public readonly record struct ShopItem(ContentId<ItemDefinition> Item, int BuyPrice, int SellPrice);
