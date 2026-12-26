using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>
/// A fact: an entity picked a ground item up.
/// </summary>
/// <remarks>
/// The ground-item entity is despawned by the same structural change, so consumers must not treat the
/// event as permission to read the ground item's components afterwards.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that picked the item up.</param>
/// <param name="GroundItem">The zone-local handle of the ground item that was picked up.</param>
/// <param name="Tick">The tick at which the item was picked up.</param>
[Event("rpg.item_picked_up")]
public readonly partial record struct ItemPickedUpEvent(EntityHandle Entity, EntityHandle GroundItem, Tick Tick);
