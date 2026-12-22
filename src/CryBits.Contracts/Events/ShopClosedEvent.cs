using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>A fact for one player: the server closed their shop, for example because they walked away.</summary>
/// <param name="Entity">The zone-local handle of the entity whose shop closed.</param>
/// <param name="Tick">The tick at which it closed.</param>
public readonly record struct ShopClosedEvent(EntityHandle Entity, Tick Tick);
