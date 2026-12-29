using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>
/// A fact: an entity sold items to a shop.
/// </summary>
/// <remarks>
/// The total price is the amount the server actually paid, computed from content rules. The event is
/// emitted after the currency and inventory changes commit in the same tick.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that sold the items.</param>
/// <param name="Item">The item definition that was sold.</param>
/// <param name="Amount">The number of items sold.</param>
/// <param name="TotalPrice">The total currency paid.</param>
/// <param name="Tick">The tick at which the sale committed.</param>
[Event("rpg.shop_sale")]
public readonly partial record struct ShopSaleEvent(
    EntityHandle Entity,
    ContentId<ItemDefinition> Item,
    int Amount,
    int TotalPrice,
    Tick Tick
);
