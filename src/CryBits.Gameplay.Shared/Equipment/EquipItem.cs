using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>Equip the item of a slot.</summary>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.equip")]
public readonly partial record struct EquipItem(int InventorySlot);
