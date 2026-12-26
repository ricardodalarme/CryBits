using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>Unequip one slot; a slot index of -1 means the named slot.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="SlotIndex">The slot index.</param>
[Command("rpg.unequip")]
public readonly partial record struct UnequipItem(EquipmentSlot Slot, int SlotIndex);
