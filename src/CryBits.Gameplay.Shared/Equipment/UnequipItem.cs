using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>Unequip one slot; a slot index of -1 means the named slot.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="SlotIndex">The slot index.</param>
[Command("rpg.unequip")]
public readonly partial record struct UnequipItem(EquipmentSlot Slot, int SlotIndex) : ICheckedCommand
{
    /// <summary>The slot index that means "use <see cref="Slot"/>".</summary>
    public const int NoSlotIndex = -1;

    /// <inheritdoc />
    public void Check()
    {
        if (SlotIndex == NoSlotIndex)
        {
            CommandGuard.Defined(Slot, nameof(Slot));
        }
        else
        {
            CommandGuard.Slot(SlotIndex, EquipmentState.Capacity, nameof(SlotIndex));
        }
    }
}
