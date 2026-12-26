using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>Bind an inventory item to the hotbar; slot -1 clears.</summary>
/// <param name="HotbarSlot">The hotbar slot.</param>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.bind_hotbar")]
public readonly partial record struct BindHotbar(int HotbarSlot, int InventorySlot);
