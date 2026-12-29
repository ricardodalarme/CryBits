using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// A fact: an item was removed from one equipment slot.
/// </summary>
/// <remarks>
/// Derived stats and maximum vitals are recomputed from the new equipment before this event is visible
/// to the next phase.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that unequipped the item.</param>
/// <param name="Slot">The equipment slot that was cleared.</param>
/// <param name="Tick">The tick at which the item was unequipped.</param>
[Event("rpg.item_unequipped")]
public readonly partial record struct ItemUnequippedEvent(EntityHandle Entity, EquipmentSlot Slot, Tick Tick);
