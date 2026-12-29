using CryBits.Content.Definitions.Shops;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>A fact for one player: a shop is now open for them.</summary>
/// <param name="Entity">The zone-local handle of the entity that opened the shop.</param>
/// <param name="Shop">The shop. Its stock and prices are in the content.</param>
/// <param name="Tick">The tick at which it opened.</param>
[Event("rpg.shop_opened")]
public readonly partial record struct ShopOpenedEvent(EntityHandle Entity, ContentId<ShopDefinition> Shop, Tick Tick);
