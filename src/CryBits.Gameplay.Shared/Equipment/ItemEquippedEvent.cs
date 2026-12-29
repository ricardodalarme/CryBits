using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// A fact: an item was equipped into one slot.
/// </summary>
/// <remarks>
/// Derived stats and maximum vitals are recomputed from the new equipment before this event is visible
/// to the next phase.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that equipped the item.</param>
/// <param name="Slot">The equipment slot that now holds the item.</param>
/// <param name="Tick">The tick at which the item was equipped.</param>
[Event("rpg.item_equipped")]
public readonly partial record struct ItemEquippedEvent(EntityHandle Entity, EquipmentSlot Slot, Tick Tick);
