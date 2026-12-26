using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Inventory;

/// <summary>Use an inventory slot.</summary>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.use_item")]
public readonly partial record struct UseItem(int InventorySlot);
