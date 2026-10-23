using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: an entity bought items from a shop.
/// </summary>
/// <remarks>
/// The total price is the amount the server actually charged, computed from content rules. The event is
/// emitted after the currency and inventory changes commit in the same tick.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that bought the items.</param>
/// <param name="Item">The item definition that was bought.</param>
/// <param name="Amount">The number of items bought.</param>
/// <param name="TotalPrice">The total currency charged.</param>
/// <param name="Tick">The tick at which the purchase committed.</param>
public readonly record struct ShopPurchaseEvent(
    EntityHandle Entity,
    ContentId<ItemDefinition> Item,
    int Amount,
    int TotalPrice,
    Tick Tick);
