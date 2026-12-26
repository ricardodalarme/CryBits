using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// A request to remove whatever the entity wears in one equipment slot.
/// </summary>
/// <remarks>
/// The equipment system validates that the slot is filled and that the inventory has room for the
/// returned stack. Only the slot identity is validated here. A content-defined slot is named by its
/// absolute slot index; the built-in slots keep their enum value.
/// </remarks>
public readonly record struct UnequipCommand
{
    /// <summary>The value that means "use the built-in slot enum".</summary>
    public const int NoSlotIndex = -1;

    /// <summary>Creates an unequip request for a built-in equipment slot.</summary>
    /// <param name="actor">The entity that unequips the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="slot">The equipment slot to clear.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="slot"/> is not a defined
    /// <see cref="EquipmentSlot"/>.
    /// </exception>
    public UnequipCommand(EntityHandle actor, uint sequence, EquipmentSlot slot)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Defined(slot, nameof(slot));

        Actor = actor;
        Sequence = sequence;
        Slot = slot;
        SlotIndex = NoSlotIndex;
    }

    /// <summary>Creates an unequip request for a content-defined equipment slot.</summary>
    /// <param name="actor">The entity that unequips the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="slotIndex">The absolute slot index, from 0 to the equipment capacity - 1.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="slotIndex"/> is outside the capacity.
    /// </exception>
    public UnequipCommand(EntityHandle actor, uint sequence, int slotIndex)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(slotIndex, CryBits.Gameplay.Shared.Equipment.EquipmentState.Capacity, nameof(slotIndex));

        Actor = actor;
        Sequence = sequence;
        Slot = EquipmentSlot.Weapon;
        SlotIndex = slotIndex;
    }

    /// <summary>Gets the entity that unequips the item.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the built-in equipment slot to clear when <see cref="SlotIndex"/> is absent.</summary>
    public EquipmentSlot Slot { get; }

    /// <summary>Gets the absolute slot index to clear, or <see cref="NoSlotIndex"/> for a built-in slot.</summary>
    public int SlotIndex { get; }
}
