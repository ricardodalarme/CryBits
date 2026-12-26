using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>Sell to a shop.</summary>
/// <param name="Shop">The shop.</param>
/// <param name="Item">The item.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.shop_sell")]
public readonly partial record struct SellItem(ContentId<ShopDefinition> Shop, ContentId<ItemDefinition> Item, int Amount);
