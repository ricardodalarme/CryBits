using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>
/// A fact: an entity dropped items and a ground item was created.
/// </summary>
/// <remarks>
/// The ground-item entity is spawned by the same structural change, so the handle is already live when
/// the event becomes visible in the next phase.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that dropped the items.</param>
/// <param name="GroundItem">The zone-local handle of the ground item that was created.</param>
/// <param name="Tick">The tick at which the items were dropped.</param>
[Event("rpg.item_dropped")]
public readonly partial record struct ItemDroppedEvent(EntityHandle Entity, EntityHandle GroundItem, Tick Tick);
