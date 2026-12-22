using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: an item was consumed or triggered from an inventory slot.
/// </summary>
/// <remarks>
/// The event reports the slot, not the item identity, because the caller already addressed the slot and
/// the inventory state is replicated separately. The event only says that the use succeeded.
/// </remarks>
/// <param name="Entity">The zone-local handle of the entity that used the item.</param>
/// <param name="Slot">The zero-based inventory slot the item came from.</param>
/// <param name="Tick">The tick at which the item was used.</param>
public readonly record struct ItemUsedEvent(EntityHandle Entity, int Slot, Tick Tick);
