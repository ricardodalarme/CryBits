using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>A fact for one player: the server closed their shop, for example because they walked away.</summary>
/// <param name="Entity">The zone-local handle of the entity whose shop closed.</param>
/// <param name="Tick">The tick at which it closed.</param>
[Event("rpg.shop_shut")]
public readonly partial record struct ShopClosedEvent(EntityHandle Entity, Tick Tick);
