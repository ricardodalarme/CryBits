using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>Move units between inventory slots.</summary>
/// <param name="FromSlot">The from slot.</param>
/// <param name="ToSlot">The to slot.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.move_item")]
public readonly partial record struct MoveItem(int FromSlot, int ToSlot, int Amount);
