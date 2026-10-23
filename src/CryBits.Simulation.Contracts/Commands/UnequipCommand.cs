using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to remove whatever the entity wears in one equipment slot.
/// </summary>
/// <remarks>
/// The equipment system validates that the slot is filled and that the inventory has room for the
/// returned stack. Only the slot identity is validated here.
/// </remarks>
public readonly record struct UnequipCommand
{
    /// <summary>Creates an unequip request.</summary>
    /// <param name="actor">The entity that unequips the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="slot">The equipment slot to clear.</param>
    /// <exception cref="ArgumentOutOfRangeException">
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
    }

    /// <summary>Gets the entity that unequips the item.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the equipment slot to clear.</summary>
    public EquipmentSlot Slot { get; }
}
